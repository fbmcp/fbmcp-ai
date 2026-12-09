// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

namespace Fbmcp.Assist;

/// <summary>Where fbmcp-c is. fbmcp-assist calls it only to check tile specs (<c>POST /api/v1/tiles/check</c>).</summary>
internal sealed class FbmcpCOptions
{
    public const string Section = "FbmcpC";

    public Uri BaseUrl { get; set; } = new("http://localhost:5080");

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>Where fbmcp-query is. Its MCP tools read fbmcp-c's data for the model.</summary>
internal sealed class QueryOptions
{
    public const string Section = "Query";

    /// <summary>fbmcp-query's MCP endpoint, for example <c>http://localhost:5090/mcp</c>.</summary>
    public Uri McpUrl { get; set; } = new("http://localhost:5090/mcp");

    /// <summary>The audience fbmcp-query accepts: its own client id.</summary>
    public string Audience { get; set; } = "fbmcp-mcp";

    /// <summary>
    /// The fbmcp-query tools the model may use. Empty: all of them. The row tools return log lines, which cost many
    /// tokens; leave them out for small local models.
    /// </summary>
    public IList<string> Tools { get; } = [];
}

/// <summary>The Keycloak realm, this service's own client, and fbmcp-c's audience.</summary>
internal sealed class KeycloakOptions
{
    public const string Section = "Keycloak";

    /// <summary>The realm URL as it appears in tokens (<c>iss</c>).</summary>
    public string Authority { get; set; } = "http://localhost:8080/realms/fbmcp";

    /// <summary>Where to read the realm's OIDC metadata when it differs from <see cref="Authority"/> (inside Docker).</summary>
    public string? MetadataAddress { get; set; }

    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>This service's client id. Incoming tokens (daph's) must carry it as audience.</summary>
    public string ClientId { get; set; } = "fbmcp-assist";

    /// <summary>This service's client secret, used only for token exchange.</summary>
    public string ClientSecret { get; set; } = "";

    /// <summary>The token endpoint for token exchange. Empty: <c>{Authority}/protocol/openid-connect/token</c>.</summary>
    public string? TokenEndpoint { get; set; }

    /// <summary>fbmcp-c's client id, the audience of tokens for fbmcp-c.</summary>
    public string FbmcpCAudience { get; set; } = "fbmcp-c";

    /// <summary>The client whose roles daph's token carries (<c>resource_access</c>). Its admin may change the model.</summary>
    public string RolesClient { get; set; } = "fbmcp-c";

    /// <summary>The role of <see cref="RolesClient"/> that may change the model in daph.</summary>
    public string AdminRole { get; set; } = "admin";

    public Uri ResolvedTokenEndpoint() =>
        new(string.IsNullOrEmpty(TokenEndpoint) ? Authority.TrimEnd('/') + "/protocol/openid-connect/token" : TokenEndpoint);
}

/// <summary>The model: which API it speaks, where it runs and its name.</summary>
internal sealed class LlmOptions
{
    /// <summary>
    /// The model server hosts an admin may choose in daph (comma-separated). The host of the configured
    /// <c>Llm:BaseUrl</c>, api.openai.com and api.anthropic.com are always allowed. Anything else is refused, so the
    /// setting cannot point fbmcp-assist at the stack's own services or a cloud metadata address.
    /// </summary>
    public string AllowedHosts { get; set; } = "";

    public const string Section = "Llm";

    /// <summary>
    /// <c>openai</c>: any OpenAI-compatible chat API (llama.cpp's llama-server, Ollama, vLLM, LM Studio, OpenAI).
    /// <c>anthropic</c>: the Claude API.
    /// </summary>
    public string Provider { get; set; } = "openai";

    /// <summary>For <c>openai</c>: the API's base URL, for example <c>http://localhost:8081/v1</c>. Empty: OpenAI's own API.</summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>The model name. Empty: the provider's default (<c>claude-opus-5-5</c> for anthropic).</summary>
    public string Model { get; set; } = "";

    /// <summary>The API key. Local servers usually need none. For anthropic, empty reads <c>ANTHROPIC_API_KEY</c>.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>
    /// True when the model runs outside this installation, so questions and tool results leave it. daph shows this to
    /// the user. Empty: true for anthropic and for openai without <see cref="BaseUrl"/>, false otherwise.
    /// </summary>
    public bool? Cloud { get; set; }

    /// <summary>The most model calls with tool calls in one answer. Each round is one call to the model.</summary>
    public int MaxToolRounds { get; set; } = 6;

    /// <summary>The most tokens in one model answer.</summary>
    public int MaxOutputTokens { get; set; } = 12000;

    /// <summary>How long one answer may take, all rounds included.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Where the model settings an admin changes in daph are kept, relative to the content root. They win over
    /// Provider, BaseUrl, Model, ApiKey and Cloud. The file holds the API key: keep it readable by this service only.
    /// </summary>
    public string SettingsFile { get; set; } = "data/model-settings.json";

    /// <summary>
    /// True once AI mode was switched off in daph: from then on the deployment's own key (<c>ANTHROPIC_API_KEY</c>) is
    /// never used, and an admin must enter a key again to switch AI mode on.
    /// </summary>
    public bool IgnoreEnvironmentKey { get; set; }

    public bool IsAnthropic => string.Equals(Provider, "anthropic", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when a model is set up: a local server's address and model name, or an API key. Without one, AI mode is off.
    /// </summary>
    public bool IsConfigured => IsAnthropic
        ? ApiKey.Length > 0 || (!IgnoreEnvironmentKey && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")))
        : string.Equals(Provider, "openai", StringComparison.OrdinalIgnoreCase) && Model.Length > 0 && (BaseUrl is not null || ApiKey.Length > 0);

    /// <summary>The host questions go to: the address's host, or the provider's own API when there is no address.</summary>
    public string Host => BaseUrl?.Host ?? (IsAnthropic ? "api.anthropic.com" : "api.openai.com");

    public bool IsCloud => Cloud ?? (IsAnthropic || BaseUrl is null);

    public string ResolvedModel => Model.Length > 0 ? Model : IsAnthropic ? "claude-opus-5-5" : "";
}
