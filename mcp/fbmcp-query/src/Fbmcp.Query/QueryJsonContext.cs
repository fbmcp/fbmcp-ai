// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Serialization;
using Fbmcp.Query.Api;

namespace Fbmcp.Query;

/// <summary>
/// JSON for fbmcp-c's answers and Keycloak's token answers. Web defaults (camelCase, case-insensitive), and numbers
/// may come as strings, as fbmcp-c's OpenAPI document allows.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(ProblemDto))]
[JsonSerializable(typeof(PageOf<WorkflowDto>))]
[JsonSerializable(typeof(RevisionDto))]
[JsonSerializable(typeof(List<SummaryTotalDto>))]
[JsonSerializable(typeof(List<CategoryTotalDto>))]
[JsonSerializable(typeof(List<CategorySeriesDto>))]
[JsonSerializable(typeof(PageOf<RowDto>))]
[JsonSerializable(typeof(RowDto))]
[JsonSerializable(typeof(RowHistogramDto))]
[JsonSerializable(typeof(RowSeriesDto))]
[JsonSerializable(typeof(List<RowAttrDto>))]
[JsonSerializable(typeof(PageOf<RunDto>))]
[JsonSerializable(typeof(PageOf<CategoryTotalDto>))]
[JsonSerializable(typeof(PageOf<MeasureTotalDto>))]
[JsonSerializable(typeof(MeasuresAsOfDto))]
[JsonSerializable(typeof(JoinDto))]
[JsonSerializable(typeof(RunDetailDto))]
[JsonSerializable(typeof(List<AgentDto>))]
[JsonSerializable(typeof(List<RuleDto>))]
[JsonSerializable(typeof(List<RuleTotalDto>))]
[JsonSerializable(typeof(RuleDurationSeriesDto))]
[JsonSerializable(typeof(RuleResultDto))]
[JsonSerializable(typeof(OverviewDto))]
[JsonSerializable(typeof(System.Text.Json.Nodes.JsonObject))]
[JsonSerializable(typeof(System.Text.Json.Nodes.JsonNode))]
internal sealed partial class QueryJsonContext : JsonSerializerContext;
