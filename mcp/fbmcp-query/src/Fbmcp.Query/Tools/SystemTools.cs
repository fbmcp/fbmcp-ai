// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text.Json.Nodes;
using Fbmcp.Auth;
using Fbmcp.Query.Api;
using ModelContextProtocol.Server;
using static Fbmcp.Query.Tools.ToolSupport;

namespace Fbmcp.Query.Tools;

internal sealed record RunOut(
    string RunId, string WorkflowId, string AgentId, string Origin, string Status, long RowCount,
    string CreatedAt, string? FinishedAt, string? FirstEventAt, string? LastEventAt, string? WorkId, string? CycleId, string? Link);

internal sealed record RunsOut(int Total, int Shown, IReadOnlyList<RunOut> Runs);

internal sealed record RunDetailOut(RunOut Run, JsonNode? Result, string? Note);

internal sealed record AgentOut(
    string Id, string? DisplayName, bool Online, bool Disabled, string? Host, string? Version,
    IReadOnlyList<string> Workflows, string? LastSeenAt);

internal sealed record AgentsOut(IReadOnlyList<AgentOut> Agents, string Note);

internal sealed record WhoAmIOut(string Name, IReadOnlyList<string> Roles);

/// <summary>Questions about the system itself: did the agents run, are they online, who am I signed in as.</summary>
[McpServerToolType]
internal sealed class SystemTools(OperatorClient api, PortalLinks links, AuthApiClient auth, IHttpContextAccessor http)
{
    // A run result holds its summaries and category counts. Larger results are left out to keep answers small.
    private const int MaxResultChars = 20_000;

    [McpServerTool(Name = "list_runs", Title = "List workflow runs", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists the most recent workflow runs (one run = one workflow on one set of archives by one agent), newest " +
        "first, with status and row counts. Use it to check whether data is missing because nothing ran.")]
    public Task<RunsOut> ListRuns(
        [Description("Only runs of this workflow id.")] string? workflow = null,
        [Description("Only runs of this agent id (from list_agents).")] string? agent = null,
        [Description("Most runs to return, 1-100 (default 20).")] int limit = 20,
        CancellationToken ct = default) => Run(async () =>
    {
        int n = Clamp(limit, 1, 100, "limit");
        PageOf<RunDto> page = await api.RunsAsync(Blank(workflow), Blank(agent), n, ct).ConfigureAwait(false);
        return new RunsOut(page.Total, page.Items.Count, [.. page.Items.Select(ToOut)]);
    });

    [McpServerTool(Name = "get_run", Title = "Get one run", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns one run with its result (exit status, counts, summaries) by the run id from list_runs.")]
    public Task<RunDetailOut> GetRun(
        [Description("Run id from list_runs.")] string runId,
        CancellationToken ct = default) => Run(async () =>
    {
        string id = Blank(runId) ?? throw new ArgumentException("'runId' is required. Call list_runs to find one.");
        RunDetailDto d = await api.RunAsync(id, ct).ConfigureAwait(false);
        string? json = d.Result?.ToJsonString();
        return json is not null && json.Length > MaxResultChars
            ? new RunDetailOut(ToOut(d.Run), null,
                $"The run result is {json.Length} characters and was left out. Use count_matches with this workflow for its counts.")
            : new RunDetailOut(ToOut(d.Run), d.Result, null);
    });

    [McpServerTool(Name = "list_agents", Title = "List agents", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists the fbmcp-w agents (the machines that read the archives): online or not, version, and which workflows each runs.")]
    public Task<AgentsOut> ListAgents(CancellationToken ct = default) => Run(async () =>
    {
        IReadOnlyList<AgentDto> agents = await api.AgentsAsync(ct).ConfigureAwait(false);
        return new AgentsOut(
            [.. agents.OrderBy(a => a.Id, StringComparer.Ordinal).Select(a => new AgentOut(
                a.Id, a.DisplayName, a.Online, a.Disabled, a.Host, a.FbmcpVersion, a.Workflows ?? [],
                a.LastSeenAt is { } t ? TimeRange.Iso(t) : null))],
            "online means the agent contacted fbmcp-c within the last 90 seconds.");
    });

    [McpServerTool(Name = "whoami", Title = "Who am I", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The signed-in user as fbmcp-a sees them, with their roles. Use it when a tool reports a permission error.")]
    public Task<WhoAmIOut> WhoAmI(CancellationToken ct = default) => Run(async () =>
    {
        string token = AuthTokens.Bearer(http.HttpContext!.Request) ?? throw new UnauthorizedAccessException("No signed-in user.");
        AuthUser me = await auth.MeAsync(token, ct).ConfigureAwait(false);
        return new WhoAmIOut(me.UserName, me.Roles);
    });

    private RunOut ToOut(RunDto r) => new(
        r.RunId, r.WorkflowId, r.AgentId, r.Origin, r.Status, r.RowCount, TimeRange.Iso(r.CreatedAt),
        Iso(r.FinishedAt), Iso(r.FirstEventAt), Iso(r.LastEventAt), r.WorkId, r.CycleId, links.Run(r.WorkId));

    private static string? Iso(DateTimeOffset? t) => t is { } v ? TimeRange.Iso(v) : null;
}
