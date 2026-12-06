// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net.Http.Headers;
using Microsoft.Net.Http.Headers;

namespace Fbmcp.Admin.Auth;

/// <summary>
/// Puts the exchanged token on every call to fbmcp-c and fbmcp-assist: the current MCP request's bearer token, exchanged by
/// <see cref="TokenExchanger"/>. A call made outside an authenticated MCP request fails instead of going out anonymous.
/// </summary>
internal sealed class ExchangedTokenHandler(IHttpContextAccessor accessor, TokenExchanger exchanger) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string? subject = BearerToken(accessor.HttpContext);
        if (subject is null)
        {
            throw new TokenExchangeException("No signed-in user on this request.");
        }
        string token = await exchanger.ExchangeAsync(subject, cancellationToken).ConfigureAwait(false);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    internal static string? BearerToken(HttpContext? context)
    {
        string? header = context?.Request.Headers[HeaderNames.Authorization];
        const string prefix = "Bearer ";
        return header is not null && header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && header.Length > prefix.Length
            ? header[prefix.Length..].Trim()
            : null;
    }
}
