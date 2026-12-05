// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json.Nodes;

namespace Fbmcp.Query.Api;

// The shapes of fbmcp-c's operator API (fbmcp-c/docs/api/operator.openapi.json), only the fields fbmcp-query reads.
// Unknown fields are ignored, so fbmcp-c may add fields without breaking this server.

internal sealed record PageOf<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

internal sealed record WorkflowDto(string Id, long LatestRevision, string? Description, DateTimeOffset UpdatedAt);

internal sealed record RevisionDto(string WorkflowId, long Revision, JsonObject? Config, DateTimeOffset UpdatedAt);

internal sealed record SummaryTotalDto(string? Terminal, string? Day, long Matched, int Runs, DateTimeOffset? FirstTs, DateTimeOffset? LastTs);

internal sealed record CategoryTotalDto(string Name, string Value, long Matched, int Runs, DateTimeOffset? FirstTs, DateTimeOffset? LastTs);

internal sealed record CategorySeriesDto(string? Day, string? Name, string? Value, long Matched, int Runs);

internal sealed record RowDto(
    long Id, string RunId, string Workflow, string Terminal, string Archive, string? InnerArchive, string File, long Line,
    string Raw, DateTimeOffset? Ts, JsonObject? Attrs);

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

internal sealed record MeDto(string Id, string Name, IReadOnlyList<string> Roles);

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

internal sealed record ProblemDto(string? Title, string? Detail, Dictionary<string, string[]>? Errors);

/// <summary>The filters every row endpoint takes (fbmcp-c docs/features/row-queries.md).</summary>
internal sealed record RowFilter(
    string? Workflow, string? Terminal, string? Archive, string? File, string? Text, string? Attrs,
    DateTimeOffset From, DateTimeOffset To, string? RunId = null);
