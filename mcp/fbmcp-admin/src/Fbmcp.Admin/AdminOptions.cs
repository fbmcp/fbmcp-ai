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

/// <summary>Where the services are that keep what guests write, with the models that read it (<c>/api/v1/ai/…</c>).</summary>
internal sealed class GuestTextsOptions
{
    public const string Section = "GuestTexts";

    /// <summary>fbmcp-crud-real-estate's base address, for the reviews. Empty: this installation has no houses, and the tools say so.</summary>
    public Uri? ReviewsUrl { get; set; }

    /// <summary>fbmcp-messages' base address. Empty: this installation keeps no messages, and the tools say so.</summary>
    public Uri? MessagesUrl { get; set; }

    /// <summary>The audience that the tokens of both need.</summary>
    public string Audience { get; set; } = "fbmcp-crud";

    /// <summary>How long one call may take. Trying two models waits up to a minute for each.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(150);
}

/// <summary>The realm MCP clients sign in to, which the protected resource metadata names.</summary>
internal sealed class KeycloakOptions
{
    public const string Section = "Keycloak";

    /// <summary>The realm URL as MCP clients see it, for example <c>http://localhost:8080/realms/fbmcp</c>.</summary>
    public string Authority { get; set; } = "http://localhost:8080/realms/fbmcp";
}

/// <summary>Settings of the MCP endpoint itself.</summary>
internal sealed class McpOptions
{
    public const string Section = "Mcp";

    /// <summary>The MCP endpoint's public URL, the OAuth resource it protects, for example <c>http://localhost:5110/mcp</c>.</summary>
    public Uri PublicUrl { get; set; } = new("http://localhost:5110/mcp");
}
