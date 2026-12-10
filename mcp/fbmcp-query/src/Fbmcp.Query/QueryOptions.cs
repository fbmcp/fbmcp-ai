// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

namespace Fbmcp.Query;

/// <summary>Where fbmcp-c is. fbmcp-query reads all data from its operator API (<c>/api/v1</c>).</summary>
internal sealed class FbmcpCOptions
{
    public const string Section = "FbmcpC";

    /// <summary>fbmcp-c's base address, for example <c>http://localhost:5080</c>.</summary>
    public Uri BaseUrl { get; set; } = new("http://localhost:5080");

    /// <summary>How long one call to fbmcp-c may take.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>The realm MCP clients sign in to, which the protected resource metadata names.</summary>
internal sealed class KeycloakOptions
{
    public const string Section = "Keycloak";

    /// <summary>The realm URL as MCP clients see it, for example <c>http://localhost:8080/realms/fbmcp</c>.</summary>
    public string Authority { get; set; } = "http://localhost:8080/realms/fbmcp";

    /// <summary>This server's client id: the audience its tokens must carry (also <c>Auth:Audience</c>).</summary>
    public string ClientId { get; set; } = "fbmcp-mcp";
}

/// <summary>Settings of the MCP endpoint itself.</summary>
internal sealed class McpOptions
{
    public const string Section = "Mcp";

    /// <summary>The MCP endpoint's public URL, the OAuth resource it protects, for example <c>http://localhost:5090/mcp</c>.</summary>
    public Uri PublicUrl { get; set; } = new("http://localhost:5090/mcp");

    /// <summary>The daph portal's public URL. Answers link to the same view there. Empty: no links.</summary>
    public Uri? PortalUrl { get; set; }
}
