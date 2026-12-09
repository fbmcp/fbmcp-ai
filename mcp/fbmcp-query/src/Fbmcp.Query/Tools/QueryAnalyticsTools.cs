// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fbmcp.Query.Api;
using ModelContextProtocol.Server;
using static Fbmcp.Query.Tools.ToolSupport;

namespace Fbmcp.Query.Tools;

[McpServerToolType]
internal sealed class QueryAnalyticsTools(OperatorClient api, TimeProvider clock)
{
    [McpServerTool(Name = "query_analytics", Title = "Query multi-dimensional analytics", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Runs an arbitrary multi-dimensional analytical query (count, sum, avg, min, max, p10, p50, p90, p95, first, last) " +
        "over any workflow—both time-series and dateless tabular/snapshot datasets. Supports 0-2 groupBy dimensions " +
        "(field names, @source, @time, or cross-workflow dimensions sharing a subject field) and structured filters " +
        "(eq, neq, in, range, contains, isNull, notNull). Personal fields are always refused.")]
    public Task<JsonObject> QueryAnalytics(
        [Description("Primary workflow id from list_workflows.")] string workflow,
        [Description("Optional comma-separated list of 2-20 workflow ids to query together.")] string? workflows = null,
        [Description(TimeRange.RangeHelp + " Leave empty (with from/to empty) to query every row, including dateless datasets.")] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("Optional time bucket size when grouping by @time: auto, minute, hour, day, week, month.")] string? bucket = null,
        [Description("Optional JSON array of filters, e.g. [{\"field\":\"region\",\"op\":\"eq\",\"value\":\"EMEA\"},{\"field\":\"amount\",\"op\":\"range\",\"min\":100}].")] string? filtersJson = null,
        [Description("Optional JSON array of 0-2 groupBy objects or field names, e.g. [{\"field\":\"region\"},{\"field\":\"@time\",\"bucket\":\"day\"}].")] string? groupByJson = null,
        [Description("Optional JSON array of 1-8 metric objects, e.g. [{\"field\":\"amount\",\"agg\":\"sum\",\"alias\":\"total\"}]. Defaults to count.")] string? metricsJson = null,
        [Description("Optional sort column (metric alias, group0, or group1).")] string? sortBy = null,
        [Description("Sort descending (default true).")] bool desc = true,
        [Description("Page number (from 1, default 1).")] int page = 1,
        [Description("Page size (1-500, default 50).")] int pageSize = 50,
        CancellationToken ct = default) => Run(async () =>
    {
        string wf = Blank(workflow) ?? throw new ArgumentException("'workflow' is required.");
        var request = new JsonObject { ["workflow"] = wf };

        if (Workflows(workflows) is { } wfList)
        {
            var arr = new JsonArray();
            foreach (string id in wfList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                arr.Add(id);
            if (arr.Count > 1) request["workflows"] = arr;
        }

        bool timed = Blank(range) is not null || Blank(from) is not null || Blank(to) is not null;
        if (timed)
        {
            TimeRange r = TimeRange.Resolve(range, from, to, clock);
            request["time"] = new JsonObject
            {
                ["from"] = TimeRange.Iso(r.From),
                ["to"] = TimeRange.Iso(r.To),
                ["bucket"] = Blank(bucket) ?? "auto",
            };
        }

        if (Blank(filtersJson) is { } fj)
        {
            request["filters"] = ParseArray(fj, nameof(filtersJson));
        }
        if (Blank(groupByJson) is { } gj)
        {
            JsonArray raw = ParseArray(gj, nameof(groupByJson));
            var norm = new JsonArray();
            foreach (JsonNode? n in raw)
            {
                if (n is JsonValue v && v.TryGetValue(out string? field))
                    norm.Add(new JsonObject { ["field"] = field });
                else if (n is JsonObject obj)
                    norm.Add(obj.DeepClone());
                else
                    throw new ArgumentException("Each entry in groupByJson must be a field name or {\"field\":...}.");
            }
            request["groupBy"] = norm;
        }
        if (Blank(metricsJson) is { } mj)
        {
            request["metrics"] = ParseArray(mj, nameof(metricsJson));
        }
        if (Blank(sortBy) is { } sb) request["sortBy"] = sb;
        request["desc"] = desc;
        request["page"] = Clamp(page, 1, 100_000, "page");
        request["pageSize"] = Clamp(pageSize, 1, 500, "pageSize");

        JsonObject res = await api.QueryAnalyticsAsync(request, ct).ConfigureAwait(false);
        long totalRows = res["totalRows"]?.GetValue<long>() ?? 0;
        int totalGroups = res["totalGroups"]?.GetValue<int>() ?? 0;
        string engine = res["engine"]?.GetValue<string>() ?? "query";
        long elapsedMs = res["elapsedMs"]?.GetValue<long>() ?? 0;
        res["summaryNote"] = string.Create(CultureInfo.InvariantCulture,
            $"Read {totalRows} rows across {totalGroups} groups via {engine} in {elapsedMs} ms.");
        return res;
    });

    private static JsonArray ParseArray(string json, string paramName)
    {
        try
        {
            if (JsonNode.Parse(json) is JsonArray arr) return arr;
        }
        catch (JsonException)
        {
        }
        throw new ArgumentException($"'{paramName}' must be a valid JSON array.");
    }
}
