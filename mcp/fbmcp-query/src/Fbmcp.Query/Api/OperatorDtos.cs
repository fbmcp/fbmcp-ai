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
internal sealed record WorkflowDto(string Id, long LatestRevision, string? Description, DateTimeOffset UpdatedAt, JsonObject? Thresholds = null, JsonObject? Dataset = null, DedupeDto? Dedupe = null, string? Preset = null);

/// <summary>A dedupe workflow's stored data: its last deduped run, when, and the rows stored now.</summary>
internal sealed record DedupeDto(string RunId, DateTimeOffset At, long Rows);

/// <summary>One UTC day's measure of one dimension value as it stood at a time (fbmcp-c docs/features/measures.md).</summary>
internal sealed record MeasureAsOfDto(string Day, string Value, long N, double Sum, double? Mean);

internal sealed record MeasuresAsOfDto(DateTimeOffset AsOf, IReadOnlyList<MeasureAsOfDto> Items);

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
    bool InConfig, bool HasResults, RuleDisplayDto Display, RuleConditionDto? Condition);

/// <summary>What a rule calls an outcome, and whether it is <c>good</c>, <c>bad</c> or <c>neutral</c>.</summary>
internal sealed record RuleOutcomeDto(string Label, string Tone, bool Hide);

internal sealed record RuleImpactDto(string Label, string Kind, bool LastYear, string? Unit);

/// <summary>How a rule reads on the dashboards: the question it answers and its own words.</summary>
internal sealed record RuleDisplayDto(
    string Question, string CaseOne, string CaseMany, IReadOnlyDictionary<string, RuleOutcomeDto> Outcomes, string? SplitBy,
    RuleImpactDto? Impact, bool CaseIsProblem);

internal sealed record RuleLimitDto(string Op, double Value, string CompareTo);

/// <summary>Set for a rule about a value outside its limits (kind <c>condition</c>).</summary>
internal sealed record RuleConditionDto(string? Field, string Agg, string? By, string Bucket, RuleLimitDto Start, RuleLimitDto? End, int MinBuckets);

internal sealed record RuleImpactStatsDto(long Count, double Sum, double? Median, double? MedianPct, long Below, double? Before);

internal sealed record RuleGroupDto(
    string? Key, long Cases, IReadOnlyDictionary<string, long> Outcomes, long TotalMs, long BadMs, long? MedianMs, long? MaxMs,
    long? CaseBuckets, long? WatchedBuckets, RuleImpactStatsDto? Impact);

internal sealed record RuleCaseDto(
    DateTimeOffset Start, DateTimeOffset? End, long? DurationMs, string Outcome, string? Group, string? Terminal, long? RowId,
    double? Impact, double? ImpactFrom, int Missing, IReadOnlyDictionary<string, string> Values);

/// <summary>fbmcp-c's <c>GET /rules/results</c>: one rule's answer in total, per group, and its cases, the newest first.</summary>
internal sealed record RuleResultDto(
    DateTimeOffset? From, DateTimeOffset? To, RuleGroupDto Total, IReadOnlyList<RuleGroupDto> Groups, int GroupCount,
    IReadOnlyList<RuleCaseDto> Items);

/// <summary>Duration statistics in milliseconds; null without a timed instance.</summary>
internal sealed record RuleDurationsDto(long Count, double? Min, double? Avg, double? Max, double? P50, double? P95, double? P99);

internal sealed record RuleTotalDto(
    string Rule, string? Day, string? Terminal, string? Outcome, long Count, int Runs, RuleDurationsDto Durations,
    DateTimeOffset? FirstTs, DateTimeOffset? LastTs);

internal sealed record RuleDurationSeriesDto(DateTimeOffset Start, long BucketSeconds, int Buckets, IReadOnlyList<RuleDurationsDto> Points);

internal sealed record OverviewDayDto(string Day, long Matched);

internal sealed record OverviewTerminalDto(string Terminal, long Count);

/// <summary>One window of a rule's cases: <c>Failures</c> are the ones the rule calls a problem, <c>BadMs</c> how long they lasted together.</summary>
internal sealed record OverviewRuleWindowDto(long Count, long Completed, long Failures, long BadMs, long Timed, long? P95);

internal sealed record OverviewRuleDto(string Rule, string? Kind, OverviewRuleWindowDto Last24h, OverviewRuleWindowDto Baseline, RuleDisplayDto Display);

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
