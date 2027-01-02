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

/// <summary>The model: where it runs and its name. It speaks the OpenAI chat API.</summary>
internal sealed class LlmOptions
{
    public const string Section = "Llm";

    /// <summary>The base URL of an OpenAI-compatible API, for example <c>https://models.example.com/v1</c>. Empty: OpenAI's own API.</summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>The name the server knows the model by.</summary>
    public string Model { get; set; } = "";

    /// <summary>The API key. A server of your own may need none.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>
    /// True when the model runs outside this installation, so questions and tool results leave it. daph shows this to
    /// the user. Without <see cref="BaseUrl"/> it always counts as true.
    /// </summary>
    public bool? Cloud { get; set; }

    /// <summary>
    /// How much the model is given at once (<see cref="ModelProfiles"/>): <c>small</c>, <c>medium</c> or <c>large</c>.
    /// Empty: large for a cloud model, medium for a local one. An admin changes it in daph.
    /// </summary>
    public string Profile { get; set; } = "";

    /// <summary>
    /// A JSON object with fields that go along with each question, such as <c>{"temperature":0}</c>. Empty: none.
    /// </summary>
    public string Options { get; set; } = "";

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
    /// True when a model is set up: its name, and the server's address or an API key. Without one, AI mode is off.
    /// </summary>
    public bool IsConfigured => Model.Length > 0 && (BaseUrl is not null || ApiKey.Length > 0);

    /// <summary>The host questions go to: the address's host, or OpenAI's when there is no address.</summary>
    public string Host => BaseUrl?.Host ?? "api.openai.com";

    public bool IsCloud => BaseUrl is null || Cloud == true;

    /// <summary>
    /// Whether the model may be told about guests and tenants. Only one that runs where the admin has it under their own
    /// control may: a provider's cloud never gets personal details of people who know nothing of it. An address does not show
    /// who runs the model, so the admin has to have said that it is no cloud.
    /// </summary>
    public bool MaySeePeople => BaseUrl is not null && Cloud == false;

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
