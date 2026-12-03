// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Fbmcp.Query.Auth;

/// <summary>Keycloak refused to exchange the caller's token. The message is safe to show to the model.</summary>
internal sealed class TokenExchangeException(string message) : Exception(message);

/// <summary>
/// Swaps the caller's token (audience <c>fbmcp-mcp</c>) for a token for fbmcp-c (audience <c>fbmcp-c</c>) with
/// Keycloak's standard token exchange (RFC 8693). The new token is the same user with the same roles, so fbmcp-c
/// decides what the user may read and records it as theirs. The caller's token is never sent to fbmcp-c.
/// </summary>
internal sealed class TokenExchanger(HttpClient http, IOptions<KeycloakOptions> options, IMemoryCache cache)
{
    public const string HttpClientName = "keycloak";

    private const string GrantType = "urn:ietf:params:oauth:grant-type:token-exchange";
    private const string AccessTokenType = "urn:ietf:params:oauth:token-type:access_token";

    // Refresh a cached token this long before it expires, so a call never starts with a token about to lapse.
    private static readonly TimeSpan Margin = TimeSpan.FromSeconds(30);

    private readonly KeycloakOptions _options = options.Value;

    public async Task<string> ExchangeAsync(string subjectToken, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(subjectToken);
        string key = "tx:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(subjectToken)));
        if (cache.TryGetValue(key, out string? cached) && cached is not null)
        {
            return cached;
        }

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = GrantType,
            ["client_id"] = _options.ClientId,
            ["client_secret"] = _options.ClientSecret,
            ["subject_token"] = subjectToken,
            ["subject_token_type"] = AccessTokenType,
            ["requested_token_type"] = AccessTokenType,
            ["audience"] = _options.TargetAudience,
        });
        using HttpResponseMessage response = await http.PostAsync(_options.ResolvedTokenEndpoint(), form, ct).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new TokenExchangeException(DescribeError((int)response.StatusCode, body));
        }

        TokenResponse? token = JsonSerializer.Deserialize(body, QueryJsonContext.Default.TokenResponse);
        if (token?.AccessToken is not { Length: > 0 } accessToken)
        {
            throw new TokenExchangeException("Keycloak answered the token exchange without an access token.");
        }

        TimeSpan life = TimeSpan.FromSeconds(Math.Max(token.ExpiresIn, 0)) - Margin;
        if (life > TimeSpan.Zero)
        {
            cache.Set(key, accessToken, life);
        }
        return accessToken;
    }

    private static string DescribeError(int status, string body)
    {
        string detail = "";
        try
        {
            TokenError? e = JsonSerializer.Deserialize(body, QueryJsonContext.Default.TokenError);
            if (e?.Error is { Length: > 0 })
            {
                detail = e.Description is { Length: > 0 } ? $"{e.Error}: {e.Description}" : e.Error;
            }
        }
        catch (JsonException)
        {
            // Not JSON: keep the status only. The body may hold anything, so it is not repeated.
        }
        return detail.Length > 0
            ? $"Keycloak refused to exchange the sign-in for an fbmcp-c token ({status}, {detail})."
            : $"Keycloak refused to exchange the sign-in for an fbmcp-c token ({status}).";
    }
}

internal sealed record TokenResponse(
    [property: JsonPropertyName("access_token")] string? AccessToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);

internal sealed record TokenError(
    [property: JsonPropertyName("error")] string? Error,
    [property: JsonPropertyName("error_description")] string? Description);
