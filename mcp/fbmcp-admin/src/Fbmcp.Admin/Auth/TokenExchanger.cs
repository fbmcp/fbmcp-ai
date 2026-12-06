// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Fbmcp.Admin.Auth;

/// <summary>Keycloak refused to exchange the caller's token. The message is safe to show to the model.</summary>
internal sealed class TokenExchangeException(string message) : Exception(message);

/// <summary>
/// Swaps the caller's token (audience <c>fbmcp-admin</c>) for one token for fbmcp-c and fbmcp-assist with Keycloak's
/// standard token exchange (RFC 8693). The new token is the same user with the same fbmcp-c roles, so fbmcp-c and
/// fbmcp-assist decide what the user may change and record it as theirs. The caller's token is never sent on.
/// </summary>
internal sealed class TokenExchanger(HttpClient http, IOptions<KeycloakOptions> keycloak, IOptions<AssistOptions> assist, IMemoryCache cache)
{
    public const string HttpClientName = "keycloak";

    private const string GrantType = "urn:ietf:params:oauth:grant-type:token-exchange";
    private const string AccessTokenType = "urn:ietf:params:oauth:token-type:access_token";

    // Refresh a cached token this long before it expires, so a call never starts with a token about to lapse.
    private static readonly TimeSpan Margin = TimeSpan.FromSeconds(30);

    private readonly KeycloakOptions _options = keycloak.Value;
    private readonly AssistOptions _assist = assist.Value;

    /// <summary>The audiences the exchanged token is for: fbmcp-c, and fbmcp-assist when it is configured.</summary>
    internal IReadOnlyList<string> Audiences =>
        _assist.BaseUrl is null ? [_options.FbmcpCAudience] : [_options.FbmcpCAudience, _assist.Audience];

    public async Task<string> ExchangeAsync(string subjectToken, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(subjectToken);
        string key = "tx:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(subjectToken)));
        if (cache.TryGetValue(key, out string? cached) && cached is not null)
        {
            return cached;
        }

        List<KeyValuePair<string, string>> form =
        [
            new("grant_type", GrantType),
            new("client_id", _options.ClientId),
            new("client_secret", _options.ClientSecret),
            new("subject_token", subjectToken),
            new("subject_token_type", AccessTokenType),
            new("requested_token_type", AccessTokenType),
            .. Audiences.Select(a => new KeyValuePair<string, string>("audience", a)),
        ];
        using var content = new FormUrlEncodedContent(form);
        using HttpResponseMessage response = await http.PostAsync(_options.ResolvedTokenEndpoint(), content, ct).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new TokenExchangeException(DescribeError((int)response.StatusCode, body));
        }

        TokenResponse? token = JsonSerializer.Deserialize(body, AdminJsonContext.Default.TokenResponse);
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
            TokenError? e = JsonSerializer.Deserialize(body, AdminJsonContext.Default.TokenError);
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
            ? $"Keycloak refused to exchange the sign-in ({status}, {detail})."
            : $"Keycloak refused to exchange the sign-in ({status}).";
    }
}

internal sealed record TokenResponse(
    [property: JsonPropertyName("access_token")] string? AccessToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);

internal sealed record TokenError(
    [property: JsonPropertyName("error")] string? Error,
    [property: JsonPropertyName("error_description")] string? Description);
