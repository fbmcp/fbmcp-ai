// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

namespace Fbmcp.Admin;

/// <summary>Where fbmcp-c is. Workflows, agents and licenses are changed through its operator API (<c>/api/v1</c>).</summary>
internal sealed class FbmcpCOptions
{
    public const string Section = "FbmcpC";

    /// <summary>fbmcp-c's base address, for example <c>http://localhost:5080</c>.</summary>
    public Uri BaseUrl { get; set; } = new("http://localhost:5080");

    /// <summary>How long one call to fbmcp-c may take.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>Where fbmcp-assist is: it keeps AI mode's model and whether AI mode is on (<c>/v1/settings</c>).</summary>
internal sealed class AssistOptions
{
    public const string Section = "Assist";

    /// <summary>fbmcp-assist's base address, for example <c>http://localhost:5100</c>. Empty: the AI mode tools say so.</summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>fbmcp-assist's client id, the audience its tokens need.</summary>
    public string Audience { get; set; } = "fbmcp-assist";

    /// <summary>How long one call may take. Trying a model waits up to a minute for it.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(90);
}

/// <summary>The Keycloak realm, this server's own client, and the audiences it exchanges tokens for.</summary>
internal sealed class KeycloakOptions
{
    public const string Section = "Keycloak";

    /// <summary>The realm URL as it appears in tokens (<c>iss</c>), for example <c>http://localhost:8080/realms/fbmcp</c>.</summary>
    public string Authority { get; set; } = "http://localhost:8080/realms/fbmcp";

    /// <summary>Where to read the realm's OIDC metadata when it differs from <see cref="Authority"/> (inside Docker).</summary>
    public string? MetadataAddress { get; set; }

    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>This server's client id. Incoming tokens must carry it as audience.</summary>
    public string ClientId { get; set; } = "fbmcp-admin";

    /// <summary>This server's client secret, used only for token exchange.</summary>
    public string ClientSecret { get; set; } = "";

    /// <summary>The token endpoint used for token exchange. Empty: <c>{Authority}/protocol/openid-connect/token</c>.</summary>
    public string? TokenEndpoint { get; set; }

    /// <summary>fbmcp-c's client id. The exchanged token carries the user's roles of this client.</summary>
    public string FbmcpCAudience { get; set; } = "fbmcp-c";

    public Uri ResolvedTokenEndpoint() =>
        new(string.IsNullOrEmpty(TokenEndpoint) ? Authority.TrimEnd('/') + "/protocol/openid-connect/token" : TokenEndpoint);
}

/// <summary>Settings of the MCP endpoint itself.</summary>
internal sealed class McpOptions
{
    public const string Section = "Mcp";

    /// <summary>The MCP endpoint's public URL, the OAuth resource it protects, for example <c>http://localhost:5110/mcp</c>.</summary>
    public Uri PublicUrl { get; set; } = new("http://localhost:5110/mcp");
}
