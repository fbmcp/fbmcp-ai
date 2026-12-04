// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Fbmcp.Assist.Auth;

/// <summary>Keycloak refused to exchange the caller's token. The message is safe to show to the user.</summary>
internal sealed class TokenExchangeException(string message) : Exception(message);

/// <summary>Gives a token of the same user for another service.</summary>
internal interface ITokenSource
{
    /// <summary>Exchanges <paramref name="subjectToken"/> (daph's token for fbmcp-assist) for one with <paramref name="audience"/>.</summary>
    Task<string> ForAudienceAsync(string subjectToken, string audience, CancellationToken ct);
}

/// <summary>
/// Keycloak's standard token exchange (RFC 8693). daph's token is never sent on: fbmcp-query and fbmcp-c each get a
/// token for themselves, of the same user with the same roles, so they decide what the user may read.
/// </summary>
internal sealed class TokenExchanger(HttpClient http, IOptions<KeycloakOptions> options, IMemoryCache cache) : ITokenSource
{
    public const string HttpClientName = "keycloak";

    private const string GrantType = "urn:ietf:params:oauth:grant-type:token-exchange";
    private const string AccessTokenType = "urn:ietf:params:oauth:token-type:access_token";

    // Refresh a cached token this long before it expires, so a call never starts with a token about to lapse.
    private static readonly TimeSpan Margin = TimeSpan.FromSeconds(30);

    private readonly KeycloakOptions _options = options.Value;

    public async Task<string> ForAudienceAsync(string subjectToken, string audience, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(subjectToken);
        ArgumentException.ThrowIfNullOrEmpty(audience);
        string key = $"tx:{audience}:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(subjectToken)));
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
            ["audience"] = audience,
        });
        using HttpResponseMessage response = await http.PostAsync(_options.ResolvedTokenEndpoint(), form, ct).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new TokenExchangeException($"Keycloak refused a token for {audience} ({(int)response.StatusCode}{Detail(body)}).");
        }

        TokenResponse? token = JsonSerializer.Deserialize<TokenResponse>(body);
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

    private static string Detail(string body)
    {
        try
        {
            TokenError? e = JsonSerializer.Deserialize<TokenError>(body);
            return e?.Error is { Length: > 0 } error ? ", " + (e.Description is { Length: > 0 } d ? $"{error}: {d}" : error) : "";
        }
        catch (JsonException)
        {
            // Not JSON: keep the status only. The body may hold anything, so it is not repeated.
            return "";
        }
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);

    private sealed record TokenError(
        [property: JsonPropertyName("error")] string? Error,
        [property: JsonPropertyName("error_description")] string? Description);
}
