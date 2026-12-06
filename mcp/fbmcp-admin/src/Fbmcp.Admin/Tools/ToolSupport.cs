// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.Admin.Api;
using Fbmcp.Admin.Auth;
using ModelContextProtocol;

namespace Fbmcp.Admin.Tools;

internal static class ToolSupport
{
    /// <summary>
    /// Runs a tool body and turns the errors a caller can fix (bad arguments, the services' answers, sign-in problems)
    /// into <see cref="McpException"/>, whose message the model sees. Anything else stays a generic error.
    /// </summary>
    public static async Task<T> Run<T>(Func<Task<T>> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            return await body().ConfigureAwait(false);
        }
        catch (ArgumentException e)
        {
            throw new McpException(e.Message, e);
        }
        catch (ApiException e)
        {
            throw new McpException(e.Message, e);
        }
        catch (TokenExchangeException e)
        {
            throw new McpException(e.Message, e);
        }
        catch (HttpRequestException e)
        {
            throw new McpException("fbmcp-c, fbmcp-assist or Keycloak could not be reached.", e);
        }
        catch (TaskCanceledException e) when (e.InnerException is TimeoutException)
        {
            throw new McpException("The service took too long to answer.", e);
        }
    }

    public static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public static string Required(string? s, string name, string hint) =>
        Blank(s) ?? throw new ArgumentException($"'{name}' is required. {hint}");
}
