// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json.Nodes;

namespace Fbmcp.Query.Api;

// The shapes of fbmcp-c's operator API (fbmcp-c/docs/api/operator.openapi.json), only the fields fbmcp-query reads.
// Unknown fields are ignored, so fbmcp-c may add fields without breaking this server.

internal sealed record PageOf<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

/// <summary><c>Thresholds</c>: the attention thresholds this workflow overrides (null: the portal's defaults).</summary>
/// <summary><c>Dataset</c>: the config's <c>dataset</c> section (shape, key, field roles, source label); null when it has none.</summary>
/// <summary><c>Preset</c>: the workflow's domain (monitoring, schools, hotels, financial, real-estate); null from a fbmcp-c before 4.1.</summary>
internal sealed record WorkflowDto(string Id, long LatestRevision, string? Description, DateTimeOffset UpdatedAt, JsonObject? Thresholds = null, JsonObject? Dataset = null, SnapshotDto? Snapshot = null, string? Preset = null);

/// <summary>A snapshot workflow's current data: the committed run, when it committed, and its rows.</summary>
internal sealed record SnapshotDto(string RunId, DateTimeOffset At, long Rows);

internal sealed record RevisionDto(string WorkflowId, long Revision, JsonObject? Config, DateTimeOffset UpdatedAt);

internal sealed record SummaryTotalDto(
    string? Terminal, string? Day, long Matched, int Runs, DateTimeOffset? FirstTs, DateTimeOffset? LastTs, string? Workflow = null);

internal sealed record CategoryTotalDto(string Name, string Value, long Matched, int Runs, DateTimeOffset? FirstTs, DateTimeOffset? LastTs);

internal sealed record MeasureTotalDto(
    string Value, long N, long Invalid, double Sum, double? Mean, double? Min, double? Max, double? P50, double? P90, int Runs);

internal sealed record JoinColumnDto(string Name, string Workflow, string Kind, string Field);

internal sealed record JoinRowDto(string Subject, JsonObject Values);

internal sealed record JoinStatsDto(long N, double Mean, double Median, double Min, double Max);

internal sealed record JoinGroupDto(string? Value, long Subjects, Dictionary<string, JoinStatsDto?> Stats);

internal sealed record JoinCellDto(string? Value, string? Value2, long Subjects, Dictionary<string, JoinStatsDto?> Stats);

internal sealed record JoinCohortGroupDto(string? Value, long Subjects);

internal sealed record JoinCohortDto(long Subjects, IReadOnlyList<JoinCohortGroupDto> Groups);

internal sealed record JoinWorkflowDto(string Workflow, long Subjects, long Missing);

internal sealed record JoinDto(
    string SubjectField, IReadOnlyList<JoinColumnDto> Columns, IReadOnlyList<JoinRowDto> Items, int Page, int PageSize, int Total,
    long Matched, IReadOnlyList<JoinWorkflowDto> Workflows, IReadOnlyList<JoinGroupDto>? Groups, JoinGroupDto? Overall,
    IReadOnlyList<JoinCellDto>? Cells = null, JoinCohortDto? Cohort = null);

internal sealed record CategorySeriesDto(string? Day, string Name, string Value, long Matched, int Runs);

internal sealed record RowDto(
    long Id, string RunId, string Workflow, string Terminal, string Archive, string? InnerArchive, string File, long Line,
    string Raw, DateTimeOffset? Ts, JsonObject? Attrs, IReadOnlyList<string>? Masked = null);

internal sealed record HistogramSeriesDto(string? Key, long Total, IReadOnlyList<long> Counts);

internal sealed record RowHistogramDto(DateTimeOffset Start, int BucketSeconds, int Buckets, long Total, IReadOnlyList<HistogramSeriesDto> Series);

internal sealed record RowSeriesDto(
    DateTimeOffset Start, int BucketSeconds, int Buckets, long Total, IReadOnlyList<long> Counts,
    IReadOnlyList<double?> Min, IReadOnlyList<double?> Max, IReadOnlyList<double?> Avg);

internal sealed record RowAttrDto(string Attr, long Count, double Min, double Max);

internal sealed record RunDto(
    string RunId, string Origin, string? WorkId, string? CycleId, string AgentId, string WorkflowId, long? Revision,
    string Status, long RowCount, DateTimeOffset CreatedAt, DateTimeOffset? FirstEventAt, DateTimeOffset? LastEventAt,
    DateTimeOffset? FinishedAt);

internal sealed record RunDetailDto(RunDto Run, JsonNode? Result);

internal sealed record AgentDto(
    string Id, string? DisplayName, bool Online, bool Disabled, string? Host, string? FbmcpVersion,
    IReadOnlyList<string>? Workflows, DateTimeOffset? LastSeenAt);


internal sealed record RuleStepDto(string Name, string Mode);

internal sealed record RuleDto(
    string Workflow, string Name, string? Kind, string? Description, string? Within, IReadOnlyList<RuleStepDto>? Steps,
    bool InConfig, bool HasResults);

/// <summary>Duration statistics in milliseconds; null without a timed instance.</summary>
internal sealed record RuleDurationsDto(long Count, double? Min, double? Avg, double? Max, double? P50, double? P95, double? P99);

internal sealed record RuleTotalDto(
    string Rule, string? Day, string? Terminal, string? Outcome, long Count, int Runs, RuleDurationsDto Durations,
    DateTimeOffset? FirstTs, DateTimeOffset? LastTs);

internal sealed record RuleDurationSeriesDto(DateTimeOffset Start, long BucketSeconds, int Buckets, IReadOnlyList<RuleDurationsDto> Points);

internal sealed record OverviewDayDto(string Day, long Matched);

internal sealed record OverviewTerminalDto(string Terminal, long Count);

/// <summary>One window of a rule's instances: <c>Failures</c> is failed plus timed out; <c>P95</c> in milliseconds.</summary>
internal sealed record OverviewRuleWindowDto(long Count, long Completed, long Failures, long Failed, long Timed, long? P95);

internal sealed record OverviewRuleDto(string Rule, string? Kind, OverviewRuleWindowDto Last24h, OverviewRuleWindowDto Baseline);

internal sealed record OverviewWorkflowDto(
    string Workflow, string? Description, IReadOnlyList<OverviewDayDto> Days, DateTimeOffset? LastTs, long Last24h,
    IReadOnlyList<OverviewTerminalDto> Terminals24h, IReadOnlyList<OverviewTerminalDto> TerminalBaseline,
    IReadOnlyList<OverviewRuleDto> Rules, JsonObject? Thresholds);

/// <summary>fbmcp-c's <c>GET /overview</c>: every workflow's baseline days, last 24 hours up to <c>At</c>, terminals and rules.</summary>
internal sealed record OverviewDto(DateTimeOffset At, int BaselineDays, IReadOnlyList<OverviewWorkflowDto> Workflows);

internal sealed record ProblemDto(string? Title, string? Detail, Dictionary<string, string[]>? Errors);

/// <summary>
/// The filters every row endpoint takes (fbmcp-c docs/features/row-queries.md). <c>Workflow</c> may list several ids
/// separated by commas. <c>Rule</c> names a business rule: the calls then read its rule rows instead of match rows.
/// </summary>
internal sealed record RowFilter(
    string? Workflow, string? Terminal, string? Archive, string? File, string? Text, string? Attrs,
    DateTimeOffset From, DateTimeOffset To, string? RunId = null, string? Rule = null, bool AnyTime = false);
