// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.Auth;
using Fbmcp.Assist.Chat;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;

namespace Fbmcp.Assist.Tools;

/// <summary>The data tools of one answer, and what to close when the answer ends.</summary>
internal sealed record ToolSet(IReadOnlyList<AIFunction> Tools, IAsyncDisposable? Connection) : IAsyncDisposable
{
    public ValueTask DisposeAsync() => Connection?.DisposeAsync() ?? ValueTask.CompletedTask;
}

/// <summary>Opens the read-only data tools for one answer, as the user, for the dashboard's domain (null: every domain).</summary>
internal interface IQueryTools
{
    Task<ToolSet> OpenAsync(AssistTurn turn, string? domain, CancellationToken ct);
}

/// <summary>
/// fbmcp-query's MCP tools, over Streamable HTTP with a token of the user for fbmcp-query. One connection per answer:
/// the token is the user's, so connections are never shared. A domain's dashboard reads through the domain's endpoint.
/// Questions about the user's own houses use fbmcp-houses-mcp's tools instead, never both.
/// </summary>
internal sealed class McpQueryTools(IOptions<QueryOptions> options, IAuthTokenService tokens, IHttpClientFactory http, ILoggerFactory logs) : IQueryTools
{
    public const string HttpClientName = "fbmcp-query";
    public const string HousesClientName = "fbmcp-houses-mcp";

    public async Task<ToolSet> OpenAsync(AssistTurn turn, string? domain, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(turn);
        QueryOptions o = options.Value;
        string token = await tokens.ForAudienceAsync(turn.SubjectToken, o.Audience, ct).ConfigureAwait(false);
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = o.EndpointFor(domain),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token },
        }, http.CreateClient(Verticals.IsHouses(domain) ? HousesClientName : HttpClientName), logs);
        McpClient client = await McpClient.CreateAsync(transport, new McpClientOptions
        {
            ClientInfo = new() { Name = "fbmcp-assist", Version = typeof(McpQueryTools).Assembly.GetName().Version?.ToString(3) ?? "4.1.0" },
        }, logs, ct).ConfigureAwait(false);
        try
        {
            IList<McpClientTool> all = await client.ListToolsAsync(cancellationToken: ct).ConfigureAwait(false);
            List<AIFunction> tools = [.. all
                .Where(t => Verticals.IsHouses(domain) || o.Tools.Count == 0 || o.Tools.Contains(t.Name, StringComparer.Ordinal))
                .Select(t => (AIFunction)new StepFunction(t, turn))];
            return new ToolSet(tools, client);
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}

/// <summary>A data tool that tells daph what it is doing before it runs (a <c>step</c> event).</summary>
internal sealed class StepFunction(AIFunction inner, AssistTurn turn) : DelegatingAIFunction(inner)
{
    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        await turn.StepAsync(Describe(Name, arguments), cancellationToken).ConfigureAwait(false);
        return await base.InvokeCoreAsync(arguments, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A short line for people, for example "Counting matches per terminal, last_7d".</summary>
    internal static string Describe(string tool, IReadOnlyDictionary<string, object?> arguments)
    {
        string what = tool switch
        {
            "workflow_overview" => "Checking which workflows look unusual",
            "build_report" => "Building a report",
            "list_workflows" => "Looking up the workflows",
            "count_matches" => "Counting matches",
            "top_categories" => "Ranking category values",
            "category_trend" => "Reading category values per day",
            "match_timeline" => "Reading matches over time",
            "search_rows" => "Reading matched log lines",
            "get_row" => "Reading one log line",
            "numeric_attributes" => "Finding numeric attributes",
            "attribute_series" => "Reading an attribute over time",
            "list_rules" => "Looking up the rules",
            "rule_results" => "Reading what a rule found",
            "rule_totals" => "Counting rule outcomes",
            "rule_outcomes" => "Reading rule outcomes over time",
            "rule_durations" => "Reading rule durations over time",
            "list_runs" or "get_run" => "Checking the runs",
            "list_agents" => "Checking the agents",
            "whoami" => "Checking your access",
            "list_houses" or "get_house" => "Looking up your houses",
            "needs_me" => "Checking what needs you",
            "portfolio_summary" => "Checking how your houses are doing",
            "house_summary" => "Checking how the house is doing",
            "list_bookings" => "Reading the bookings",
            "list_tenancies" => "Checking tenants and rents",
            "platform_status" => "Checking Airbnb and Booking.com",
            "houses_calendar" => "Reading the calendar",
            "list_maintenance" => "Checking the tasks",
            "houses_money" => "Adding up the money",
            "list_ledger" => "Reading income and costs",
            "find_person" => "Looking for a guest or tenant",
            "reviews_summary" => "Checking what guests say",
            "list_reviews" => "Reading guests' reviews",
            "good_to_know" => "Reading what guests should know",
            _ => "Running " + tool,
        };
        var details = new List<string>();
        if ((Text(arguments, "by") ?? Text(arguments, "splitBy")) is { } by) details.Add("per " + by.Replace(",", " and ", StringComparison.Ordinal).Replace('_', ' '));
        if ((Text(arguments, "workflow") ?? Text(arguments, "workflow_id")) is { } wf) details.Add(wf.Replace(",", ", ", StringComparison.Ordinal));
        if (Text(arguments, "rule") is { } rule) details.Add(rule);
        if (Text(arguments, "range") is { } range) details.Add(range);
        return details.Count == 0 ? what : $"{what}, {string.Join(", ", details)}";
    }

    private static string? Text(IReadOnlyDictionary<string, object?> arguments, string key) =>
        arguments.TryGetValue(key, out object? v) && v?.ToString() is { Length: > 0 and <= 64 } s && s != "null" ? s.Trim('"') : null;
}
