// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

namespace Fbmcp.Assist;

/// <summary>Where fbmcp-c is. It checks tile specs, keeps the installation's notes and counts the tokens.</summary>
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
    /// Read through fbmcp-query's endpoint of the dashboard's domain (<c>{McpUrl}/{domain}</c>), so a hotels chat never
    /// sees monitoring workflows. A mixed (<c>general</c>) dashboard, or false here, uses <c>McpUrl</c> itself.
    /// </summary>
    public bool ScopeByDomain { get; set; } = true;

    /// <summary>
    /// The MCP endpoint of the user's own houses (fbmcp-houses-mcp), for example <c>http://localhost:5140/mcp</c>. It takes
    /// the same audience. Empty: this installation has no houses, and questions about them are refused.
    /// </summary>
    public Uri? HousesMcpUrl { get; set; }

    /// <summary>Whether this installation has houses to ask about.</summary>
    public bool HasHouses => HousesMcpUrl is { IsAbsoluteUri: true };

    /// <summary>The endpoint for one answer: the houses' own, or the domain's own when <paramref name="preset"/> is a domain.</summary>
    public Uri EndpointFor(string? preset) =>
        Chat.Verticals.IsHouses(preset) ? HousesMcpUrl ?? throw new InvalidOperationException("There are no houses here.")
        : ScopeByDomain && preset is not null && preset != "general" && Chat.Verticals.IsKnown(preset)
            ? new Uri(McpUrl.AbsoluteUri.TrimEnd('/') + "/" + preset)
            : McpUrl;

    /// <summary>
    /// The fbmcp-query tools the model may use. Empty: all of them. The row tools return log lines, which cost many
    /// tokens; leave them out for small local models.
    /// </summary>
    public IList<string> Tools { get; } = [];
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

    /// <summary>
    /// How much the model is given at once (<see cref="ModelProfiles"/>): <c>small</c>, <c>medium</c> or <c>large</c>.
    /// Empty: large for a cloud model, medium for a local one. An admin changes it in daph.
    /// </summary>
    public string Profile { get; set; } = "";

    /// <summary>The most tokens (input and output) one user may use in a UTC day. 0: no limit.</summary>
    public long DailyTokensPerUser { get; set; } = 300_000;

    /// <summary>
    /// The tokens set aside for one answer before it begins. An answer that used them reads no more data: its next call
    /// to the model is the one that writes the answer.
    /// </summary>
    public long TokensPerAnswer { get; set; } = 150_000;

    /// <summary>The most model calls with tool calls in one answer. Each round is one call to the model.</summary>
    public int MaxToolRounds { get; set; } = 6;

    /// <summary>The most tokens in one model answer.</summary>
    public int MaxOutputTokens { get; set; } = 12000;

    /// <summary>How long one answer may take, all rounds included.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// A file with model settings, relative to the content root. The settings are kept in the key service: a file that is
    /// here at the start is moved there and removed.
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

    /// <summary>
    /// Whether the model may be told about guests and tenants. Only one that runs where the admin has it under their own
    /// control may: a provider's cloud never gets personal details of people who know nothing of it. An address does not show
    /// who runs the model, so the admin has to have said that it is no cloud.
    /// </summary>
    public bool MaySeePeople => !IsAnthropic && BaseUrl is not null && Cloud == false;

    public string ResolvedModel => Model.Length > 0 ? Model : IsAnthropic ? "claude-opus-5-5" : "";

    /// <summary>The profile in use: the one set, else large for a cloud model and medium for a local one.</summary>
    public ModelProfile ResolvedProfile => ModelProfiles.Resolve(Profile, IsCloud);
}

/// <summary>
/// What a model is given at once, so small local models are not flooded and large ones are not held back.
/// </summary>
/// <param name="Name">small, medium or large.</param>
/// <param name="CompactPrompt">True: the short rules (<see cref="Chat.Prompt.Compact"/>) instead of the full ones.</param>
/// <param name="HistoryAnswers">How many earlier answers (with their questions) the model sees.</param>
/// <param name="Tools">The data tools it may use; null: all of them.</param>
/// <param name="ParallelTools">True: it may call several tools in one round.</param>
internal sealed record ModelProfile(string Name, bool CompactPrompt, int HistoryAnswers, IReadOnlyList<string>? Tools, bool ParallelTools);

internal static class ModelProfiles
{
    /// <summary>
    /// The tools a small model gets: they return few, already computed numbers. The row tools (log lines) and the rule
    /// detail tools cost many tokens and are left out.
    /// </summary>
    public static readonly IReadOnlyList<string> SmallTools =
    [
        "list_workflows", "workflow_overview", "count_matches", "top_categories", "category_trend",
        "measure_stats", "measures_as_of", "compare_subjects", "query_analytics", "rule_results", "rule_totals", "build_report",
    ];

    public static readonly ModelProfile Small = new("small", CompactPrompt: true, HistoryAnswers: 2, SmallTools, ParallelTools: false);
    public static readonly ModelProfile Medium = new("medium", CompactPrompt: false, HistoryAnswers: 6, Tools: null, ParallelTools: true);
    public static readonly ModelProfile Large = new("large", CompactPrompt: false, HistoryAnswers: 20, Tools: null, ParallelTools: true);

    public static bool IsKnown(string? name) => name is "" or "small" or "medium" or "large";

    public static ModelProfile Resolve(string? name, bool cloud) => name switch
    {
        "small" => Small,
        "medium" => Medium,
        "large" => Large,
        _ => cloud ? Large : Medium,
    };
}
