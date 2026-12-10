// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text.Json.Nodes;
using Fbmcp.Auth;
using Microsoft.AspNetCore.Http;
using ModelContextProtocol.Server;
using static Fbmcp.Admin.Tools.ToolSupport;

namespace Fbmcp.Admin.Tools;

/// <summary>Who is signed in, and with which roles: they decide which changes fbmcp-c and fbmcp-assist allow.</summary>
[McpServerToolType]
internal sealed class SystemTools(AuthApiClient auth, IHttpContextAccessor http)
{
    [McpServerTool(Name = "whoami", Title = "Who am I", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "The signed-in user as fbmcp-a sees them, with their roles. viewer reads; operator also saves workflows; admin " +
        "also changes agents, credentials, licenses and AI mode. Use it when a tool reports a permission error.")]
    public Task<JsonNode?> WhoAmI(CancellationToken ct = default) => Run<JsonNode?>(async () =>
    {
        string token = AuthTokens.Bearer(http.HttpContext!.Request)
            ?? throw new InvalidOperationException("No signed-in user on this request.");
        AuthUser me = await auth.MeAsync(token, ct).ConfigureAwait(false);
        return (JsonNode)new JsonObject
        {
            ["userId"] = me.UserId,
            ["name"] = me.UserName,
            ["roles"] = new JsonArray([.. me.Roles.Select(r => (JsonNode)r)]),
        };
    });
}
