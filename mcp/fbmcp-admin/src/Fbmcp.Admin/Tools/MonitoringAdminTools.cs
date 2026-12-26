// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text.Json.Nodes;
using Fbmcp.Admin.Api;
using ModelContextProtocol.Server;
using static Fbmcp.Admin.Tools.ToolSupport;

namespace Fbmcp.Admin.Tools;

/// <summary>
/// Headless monitoring operational actions: acknowledge/resolve alerts, manage silences, record change events,
/// and push report summaries to notification channels.
/// </summary>
[McpServerToolType]
internal sealed class MonitoringAdminTools(OperatorClient api)
{
    [McpServerTool(Name = "acknowledge_alert", Title = "Acknowledge an alert", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Acknowledges a firing monitoring alert with an optional operator note.")]
    public Task<JsonNode?> AcknowledgeAlert(
        [Description("Alert id from list_alerts.")] string alertId,
        [Description("Optional note describing triage status.")] string? note = null,
        CancellationToken ct = default) => Run(() =>
        api.AcknowledgeAlertAsync(Required(alertId, "alertId", "Provide the alert id."), Blank(note), ct));

    [McpServerTool(Name = "resolve_alert", Title = "Resolve an alert", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Resolves an active monitoring alert with an optional resolution note.")]
    public Task<JsonNode?> ResolveAlert(
        [Description("Alert id from list_alerts.")] string alertId,
        [Description("Optional resolution note.")] string? note = null,
        CancellationToken ct = default) => Run(() =>
        api.ResolveAlertAsync(Required(alertId, "alertId", "Provide the alert id."), Blank(note), ct));

    [McpServerTool(Name = "create_silence", Title = "Create an alert silence", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Creates a maintenance window silence to suppress alert notifications for matching workspace, workflows, entities, or severities.")]
    public Task<JsonNode?> CreateSilence(
        [Description("Reason for the silence.")] string comment,
        [Description("UTC ISO-8601 end time (e.g. 2026-12-26T22:00:00Z).")] string endsAt,
        [Description("Optional UTC ISO-8601 start time (defaults to now).")] string? startsAt = null,
        [Description("Optional workspace slug.")] string? workspace = null,
        [Description("Optional comma-separated workflow ids.")] string? workflowIds = null,
        [Description("Optional comma-separated entity ids.")] string? entities = null,
        [Description("Optional comma-separated severities (critical, warning, info).")] string? severities = null,
        CancellationToken ct = default) => Run(() =>
    {
        var body = new JsonObject
        {
            ["comment"] = Required(comment, "comment", "Describe why notifications are silenced."),
            ["startsAt"] = Blank(startsAt) ?? DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
            ["endsAt"] = Required(endsAt, "endsAt", "Provide a UTC ISO-8601 end timestamp."),
        };
        if (Blank(workspace) is { } ws) body["workspace"] = ws;
        if (SplitCsv(workflowIds) is { Count: > 0 } wfs) body["workflowIds"] = wfs;
        if (SplitCsv(entities) is { Count: > 0 } ents) body["entities"] = ents;
        if (SplitCsv(severities) is { Count: > 0 } sevs) body["severities"] = sevs;
        return api.CreateSilenceAsync(body, ct);
    });

    [McpServerTool(Name = "delete_silence", Title = "End an alert silence", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Deletes/ends an active alert silence by its id.")]
    public Task<JsonNode?> DeleteSilence(
        [Description("Silence id.")] string silenceId,
        CancellationToken ct = default) => Run(() =>
        api.DeleteSilenceAsync(Required(silenceId, "silenceId", "Provide the silence id."), ct));

    [McpServerTool(Name = "create_change_event", Title = "Record a change event", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Records a deploy, config, incident, or annotation marker on monitoring timelines and RCA correlation.")]
    public Task<JsonNode?> CreateChangeEvent(
        [Description("Monitoring workspace slug.")] string workspace,
        [Description("Kind: deploy, config, incident, or annotation.")] string kind,
        [Description("Short event title.")] string title,
        [Description("Optional release/version tag.")] string? version = null,
        [Description("Optional entity/service id.")] string? entity = null,
        [Description("Optional link URL (PR, release, ticket).")] string? url = null,
        CancellationToken ct = default) => Run(() =>
    {
        var body = new JsonObject
        {
            ["workspace"] = Required(workspace, "workspace", "Provide the workspace slug."),
            ["kind"] = Required(kind, "kind", "Use deploy, config, incident, or annotation."),
            ["title"] = Required(title, "title", "Provide a short title."),
        };
        if (Blank(version) is { } v) body["version"] = v;
        if (Blank(entity) is { } e) body["entity"] = e;
        if (Blank(url) is { } u) body["url"] = u;
        return api.CreateChangeEventAsync(body, ct);
    });

    [McpServerTool(Name = "deliver_report", Title = "Deliver a report to notification channels", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = true)]
    [Description("Pushes a headless Markdown summary of a report document to one or more enabled notification channels (Slack, Teams, Email, Webhook).")]
    public Task<JsonNode?> DeliverReport(
        [Description("Report document UUID.")] string reportId,
        [Description("Comma-separated notification channel ids.")] string channelIds,
        CancellationToken ct = default) => Run(() =>
    {
        if (!Guid.TryParse(reportId, out Guid id))
        {
            throw new ArgumentException("'reportId' must be a valid UUID.");
        }
        List<string> ids = [.. (channelIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal)];
        if (ids.Count == 0)
        {
            throw new ArgumentException("'channelIds' must list at least one notification channel id.");
        }
        return api.DeliverReportAsync(id, ids, ct);
    });

    private static JsonArray? SplitCsv(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var arr = new JsonArray();
        foreach (string item in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            arr.Add(item);
        }
        return arr.Count > 0 ? arr : null;
    }
}
