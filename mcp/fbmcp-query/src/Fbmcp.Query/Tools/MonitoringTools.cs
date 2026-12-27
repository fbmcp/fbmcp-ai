// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text.Json.Nodes;
using Fbmcp.Query.Api;
using ModelContextProtocol.Server;
using static Fbmcp.Query.Tools.ToolSupport;

namespace Fbmcp.Query.Tools;

/// <summary>
/// Headless monitoring read tools: workspace verdict/health, alerts, distributed traces, topology/RCA,
/// change events, log patterns, and Markdown report export.
/// </summary>
[McpServerToolType]
internal sealed class MonitoringTools(OperatorClient api)
{
    /// <summary>The tools only the monitoring domain has. The rest, log patterns and report export, read any domain's data.</summary>
    public static readonly IReadOnlyList<string> MonitoringOnly =
        ["get_monitoring_status", "list_alerts", "get_alert", "list_traces", "get_trace", "get_topology", "analyze_root_cause", "list_change_events"];

    [McpServerTool(Name = "get_monitoring_status", Title = "Get monitoring health status", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns the server-evaluated monitoring verdict, KPIs, attention items, and per-entity health states for one workspace or all monitoring workspaces.")]
    public Task<JsonNode> GetMonitoringStatus(
        [Description("Optional monitoring workspace slug. Omit to return all monitoring workspaces.")] string? workspace = null,
        CancellationToken ct = default) => Run(() => api.MonitoringStatusAsync(Blank(workspace), ct));

    [McpServerTool(Name = "list_alerts", Title = "List monitoring alerts", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists server-evaluated monitoring alerts filtered by workspace, state (pending, firing, acknowledged, resolved), severity (critical, warning, info), entity, workflow, or search text.")]
    public Task<JsonNode> ListAlerts(
        [Description("Optional workspace slug.")] string? workspace = null,
        [Description("Optional alert state: pending, firing, acknowledged, or resolved.")] string? state = null,
        [Description("Optional severity: critical, warning, or info.")] string? severity = null,
        [Description("Optional entity/terminal id.")] string? entity = null,
        [Description("Optional workflow id.")] string? workflow = null,
        [Description("Optional free-text search.")] string? q = null,
        [Description("Maximum alerts to return, 1-200 (default 50).")] int limit = 50,
        CancellationToken ct = default) => Run(() =>
        api.AlertsAsync(Blank(workspace), Blank(state), Blank(severity), Blank(entity), Blank(workflow), Blank(q), Clamp(limit, 1, 200, "limit"), ct));

    [McpServerTool(Name = "get_alert", Title = "Get alert detail", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns one alert instance with its full state transition timeline and notification delivery outcomes.")]
    public Task<JsonNode> GetAlert(
        [Description("Alert id from list_alerts.")] string alertId,
        CancellationToken ct = default) => Run(() =>
    {
        string id = Blank(alertId) ?? throw new ArgumentException("'alertId' is required.");
        return api.AlertAsync(id, ct);
    });

    [McpServerTool(Name = "list_traces", Title = "List distributed traces", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists distributed traces filtered by workspace, service, error status, and ISO-8601 UTC time window.")]
    public Task<JsonNode> ListTraces(
        [Description("Optional workspace slug.")] string? workspace = null,
        [Description("Optional service name.")] string? service = null,
        [Description("True for traces with errors only, false for error-free, omit for all.")] bool? hasError = null,
        [Description("Optional UTC ISO-8601 start time.")] string? from = null,
        [Description("Optional UTC ISO-8601 end time.")] string? to = null,
        [Description("Maximum traces to return, 1-200 (default 50).")] int limit = 50,
        CancellationToken ct = default) => Run(() =>
        api.TracesAsync(Blank(workspace), Blank(service), hasError, Blank(from), Blank(to), Clamp(limit, 1, 200, "limit"), ct));

    [McpServerTool(Name = "get_trace", Title = "Get trace waterfall", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns all spans of a single distributed trace by traceId.")]
    public Task<JsonNode> GetTrace(
        [Description("Trace id from list_traces.")] string traceId,
        CancellationToken ct = default) => Run(() =>
    {
        string id = Blank(traceId) ?? throw new ArgumentException("'traceId' is required.");
        return api.TraceAsync(id, ct);
    });

    [McpServerTool(Name = "get_topology", Title = "Get service topology", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns the service/entity dependency graph (nodes and edges) for a monitoring workspace.")]
    public Task<JsonNode> GetTopology(
        [Description("Optional workspace slug.")] string? workspace = null,
        [Description("Optional UTC ISO-8601 start time.")] string? from = null,
        [Description("Optional UTC ISO-8601 end time.")] string? to = null,
        CancellationToken ct = default) => Run(() => api.TopologyAsync(Blank(workspace), Blank(from), Blank(to), ct));

    [McpServerTool(Name = "analyze_root_cause", Title = "Analyze root cause (RCA)", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Ranks upstream root-cause suspects for an affected service or entity using topology, alerts, errors, and recent change events.")]
    public Task<JsonNode> AnalyzeRootCause(
        [Description("Monitoring workspace slug.")] string workspace,
        [Description("Affected service or entity id.")] string target,
        [Description("Optional UTC ISO-8601 start time.")] string? from = null,
        [Description("Optional UTC ISO-8601 end time.")] string? to = null,
        CancellationToken ct = default) => Run(() =>
    {
        string ws = Blank(workspace) ?? throw new ArgumentException("'workspace' is required.");
        string tgt = Blank(target) ?? throw new ArgumentException("'target' is required.");
        return api.AnalyzeRootCauseAsync(ws, tgt, Blank(from), Blank(to), ct);
    });

    [McpServerTool(Name = "list_change_events", Title = "List change events", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists deploy, config, incident, and annotation change markers for a workspace and time window.")]
    public Task<JsonNode> ListChangeEvents(
        [Description("Optional workspace slug.")] string? workspace = null,
        [Description("Optional UTC ISO-8601 start time.")] string? from = null,
        [Description("Optional UTC ISO-8601 end time.")] string? to = null,
        [Description("Maximum events to return, 1-200 (default 50).")] int limit = 50,
        CancellationToken ct = default) => Run(() =>
        api.ChangeEventsAsync(Blank(workspace), Blank(from), Blank(to), Clamp(limit, 1, 200, "limit"), ct));

    [McpServerTool(Name = "get_log_patterns", Title = "Cluster log patterns", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Clusters raw log messages into normalized Drain-style templates with counts and sample rows.")]
    public Task<JsonNode> GetLogPatterns(
        [Description("Optional workflow id.")] string? workflow = null,
        [Description("Optional entity/terminal id.")] string? terminal = null,
        [Description("Optional UTC ISO-8601 start time.")] string? from = null,
        [Description("Optional UTC ISO-8601 end time.")] string? to = null,
        [Description("Maximum pattern clusters to return, 1-100 (default 25).")] int limit = 25,
        CancellationToken ct = default) => Run(() =>
        api.RowPatternsAsync(Blank(workflow), Blank(terminal), Blank(from), Blank(to), Clamp(limit, 1, 100, "limit"), ct));

    [McpServerTool(Name = "export_report_markdown", Title = "Export report as Markdown", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Exports a stored or automatic report document as clean Markdown without needing a browser.")]
    public Task<string> ExportReportMarkdown(
        [Description("Report document UUID.")] string reportId,
        CancellationToken ct = default) => Run(() =>
    {
        if (!Guid.TryParse(reportId, out Guid id))
        {
            throw new ArgumentException("'reportId' must be a valid UUID.");
        }
        return api.ExportReportMarkdownAsync(id, ct);
    });
}
