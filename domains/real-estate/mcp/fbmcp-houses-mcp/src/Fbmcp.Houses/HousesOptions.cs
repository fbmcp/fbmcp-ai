// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

namespace Fbmcp.Houses;

/// <summary>Where fbmcp-crud's real-estate API is. The tools read the user's own houses from it.</summary>
internal sealed class CrudOptions
{
    public const string Section = "Crud";

    /// <summary>The real-estate API's base address, for example <c>http://localhost:5130</c>.</summary>
    public Uri BaseUrl { get; set; } = new("http://localhost:5130");

    /// <summary>The audience the API takes; fbmcp-a exchanges the caller's token for it.</summary>
    public string Audience { get; set; } = "fbmcp-crud";

    /// <summary>How long one call may take.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>The realm MCP clients sign in to, which the protected resource metadata names.</summary>
internal sealed class KeycloakOptions
{
    public const string Section = "Keycloak";

    /// <summary>The realm URL as MCP clients see it, for example <c>http://localhost:8080/realms/fbmcp</c>.</summary>
    public string Authority { get; set; } = "http://localhost:8080/realms/fbmcp";

    /// <summary>
    /// The audience incoming tokens must carry (also <c>Auth:Audience</c>). The MCP clients' own tokens carry
    /// <c>fbmcp-mcp</c>, the same as fbmcp-query's: a signed-in MCP client reads the user's houses as it reads the data.
    /// </summary>
    public string ClientId { get; set; } = "fbmcp-mcp";
}

/// <summary>Settings of the MCP endpoint itself.</summary>
internal sealed class McpOptions
{
    public const string Section = "Mcp";

    /// <summary>The MCP endpoint's public URL, the OAuth resource it protects, for example <c>http://localhost:5140/mcp</c>.</summary>
    public Uri PublicUrl { get; set; } = new("http://localhost:5140/mcp");
}
