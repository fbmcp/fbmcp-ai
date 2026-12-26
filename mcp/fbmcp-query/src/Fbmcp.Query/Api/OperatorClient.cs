// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Fbmcp.Query.Api;

/// <summary>fbmcp-c answered with an error. The message is written for the model and the user.</summary>
internal sealed class OperatorApiException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>
/// The read-only part of fbmcp-c's operator API (<c>/api/v1</c>) that the tools use. Every call carries the caller's
/// exchanged token (<see cref="Auth.ExchangedTokenHandler"/>), so fbmcp-c checks the caller's own roles.
/// On a domain endpoint (<see cref="DomainScope"/>) every call stays inside the domain: a workflow of another domain is
/// "not found", and a call for "every workflow" means every workflow of the domain. The one exception is
/// <see cref="EveryWorkflowAsync"/>, which only works out portal addresses.
/// </summary>
internal sealed class OperatorClient(HttpClient http, DomainScope? scope = null)
{
    public const string HttpClientName = "fbmcp-c";

    // fbmcp-c clamps pageSize to 1-500 (OperatorDtos.cs PageQuery).
    public const int MaxPageSize = 500;

    private static QueryJsonContext Json => QueryJsonContext.Default;

    /// <summary>The domain of this call; null on the all-domains endpoint.</summary>
    public string? Domain => scope?.Domain;

    /// <summary>The workflows; on a domain endpoint only the domain's.</summary>
    public Task<IReadOnlyList<WorkflowDto>> ListWorkflowsAsync(CancellationToken ct) => ListAsync(Domain, ct);

    /// <summary>
    /// Every workflow, also on a domain endpoint: a portal workspace's address depends on all of them. Only for
    /// links, never for an answer.
    /// </summary>
    public Task<IReadOnlyList<WorkflowDto>> EveryWorkflowAsync(CancellationToken ct) => ListAsync(null, ct);

    private async Task<IReadOnlyList<WorkflowDto>> ListAsync(string? domain, CancellationToken ct)
    {
        var all = new List<WorkflowDto>();
        for (int page = 1; ; page++)
        {
            PageOf<WorkflowDto> p = await GetAsync(
                Url("/api/v1/workflows", ("preset", domain), ("page", Num(page)), ("pageSize", Num(MaxPageSize))), Json.PageOfWorkflowDto, ct).ConfigureAwait(false);
            all.AddRange(p.Items);
            if (p.Items.Count == 0 || all.Count >= p.Total)
            {
                // A fbmcp-c without domains ignores ?preset= and sends no preset: then no workflow is in the domain.
                return domain is null ? all : [.. all.Where(w => w.Preset == domain)];
            }
        }
    }

    public async Task<RevisionDto> GetWorkflowAsync(string workflowId, CancellationToken ct)
    {
        await InDomainAsync(workflowId, ct).ConfigureAwait(false);
        return await GetAsync($"/api/v1/workflows/{Uri.EscapeDataString(workflowId)}", Json.RevisionDto, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SummaryTotalDto>> SummaryTotalsAsync(
        string? workflow, string? terminal, DateTimeOffset? from, DateTimeOffset? to, string by, CancellationToken ct)
    {
        workflow = await InDomainAsync(workflow, ct).ConfigureAwait(false);
        return await GetAsync(Url("/api/v1/summaries/totals",
            ("workflow", workflow), ("terminal", terminal), ("from", from is { } f ? Time(f) : null), ("to", to is { } t ? Time(t) : null), ("by", by)),
            Json.ListSummaryTotalDto, ct).ConfigureAwait(false);
    }

    /// <summary>One page of a range's category values, most matches first; a category keeps every value.</summary>
    public async Task<PageOf<CategoryTotalDto>> CategoriesAsync(
        string workflow, string? name, string? search, DateTimeOffset from, DateTimeOffset to, int page, int pageSize, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/categories",
            ("workflow", await InDomainAsync(workflow, ct).ConfigureAwait(false)), ("name", name), ("search", search), ("from", Time(from)), ("to", Time(to)),
            ("page", Num(page)), ("pageSize", Num(pageSize))),
            Json.PageOfCategoryTotalDto, ct).ConfigureAwait(false);

    /// <summary>A dataset measure per value of one dimension (fbmcp-c docs/features/measures.md); days null for every row.</summary>
    public async Task<PageOf<MeasureTotalDto>> MeasuresAsync(
        string workflow, string dimension, string measure, DateOnly? from, DateOnly? to, string? search, string sort, bool desc,
        int page, int pageSize, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/measures",
            ("workflow", await InDomainAsync(workflow, ct).ConfigureAwait(false)), ("dimension", dimension), ("measure", measure),
            ("from", from is { } f ? Day(f) : null), ("to", to is { } t ? Day(t) : null), ("search", search),
            ("sort", sort), ("desc", desc ? "true" : "false"), ("page", Num(page)), ("pageSize", Num(pageSize))),
            Json.PageOfMeasureTotalDto, ct).ConfigureAwait(false);

    /// <summary>A dedupe workflow's measure per UTC day and dimension value as it stood at a time (docs/features/measures.md).</summary>
    public async Task<MeasuresAsOfDto> MeasuresAsOfAsync(
        string workflow, DateTimeOffset asOf, string dimension, string measure, DateOnly from, DateOnly to, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/measures/asof",
            ("workflow", await InDomainAsync(workflow, ct).ConfigureAwait(false)), ("asOf", Time(asOf)), ("dimension", dimension),
            ("measure", measure), ("from", Day(from)), ("to", Day(to))),
            Json.MeasuresAsOfDto, ct).ConfigureAwait(false);

    /// <summary>Workflows side by side by subject, with the stats per value of a dimension column (docs/features/measures.md); a read, sent as a POST.</summary>
    public async Task<JoinDto> JoinAsync(JsonObject request, CancellationToken ct)
    {
        await BodyInDomainAsync(request, ct).ConfigureAwait(false);
        using var content = new StringContent(request.ToJsonString(), Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await http.PostAsync(new Uri("/api/v1/measures/join", UriKind.Relative), content, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw new OperatorApiException(response.StatusCode, Describe(response.StatusCode, body));
        }
        Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            return await JsonSerializer.DeserializeAsync(stream, Json.JoinDto, ct).ConfigureAwait(false)
                ?? throw new OperatorApiException(response.StatusCode, "fbmcp-c answered with an empty body.");
        }
    }

    /// <summary>Executes a unified multi-dimensional query against a workflow's segments and rollups.</summary>
    public async Task<JsonObject> QueryAnalyticsAsync(JsonObject request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        await BodyInDomainAsync(request, ct).ConfigureAwait(false);
        using var content = new StringContent(request.ToJsonString(), Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await http.PostAsync(new Uri("/api/v1/query", UriKind.Relative), content, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw new OperatorApiException(response.StatusCode, Describe(response.StatusCode, body));
        }
        Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            return await JsonSerializer.DeserializeAsync(stream, Json.JsonObject, ct).ConfigureAwait(false)
                ?? throw new OperatorApiException(response.StatusCode, "fbmcp-c answered with an empty body.");
        }
    }

    public async Task<IReadOnlyList<CategorySeriesDto>> CategoryTotalsAsync(
        string workflow, string? name, DateTimeOffset from, DateTimeOffset to, int maxSeries, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/categories/totals",
            ("workflow", await InDomainAsync(workflow, ct).ConfigureAwait(false)), ("name", name), ("from", Time(from)), ("to", Time(to)), ("maxSeries", Num(maxSeries)), ("by", "day")),
            Json.ListCategorySeriesDto, ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<RuleDto>> RulesAsync(string? workflow, CancellationToken ct)
    {
        if (workflow is not null)
        {
            await InDomainAsync(workflow, ct).ConfigureAwait(false);
        }
        IReadOnlyList<RuleDto> rules = await GetAsync(Url("/api/v1/rules", ("workflow", workflow)), Json.ListRuleDto, ct).ConfigureAwait(false);
        return await DomainIdsAsync(ct).ConfigureAwait(false) is { } ids ? [.. rules.Where(r => ids.Contains(r.Workflow))] : rules;
    }

    public async Task<IReadOnlyList<RuleTotalDto>> RuleTotalsAsync(
        string workflow, string? rule, string? terminal, string? outcome, DateTimeOffset from, DateTimeOffset to, string by, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/rules/totals",
            ("workflow", await InDomainAsync(workflow, ct).ConfigureAwait(false)), ("rule", rule), ("terminal", terminal), ("outcome", outcome),
            ("from", Time(from)), ("to", Time(to)), ("by", by)),
            Json.ListRuleTotalDto, ct).ConfigureAwait(false);

    /// <summary>One rule's answer; without <paramref name="from"/> and <paramref name="to"/>, over everything stored.</summary>
    public async Task<RuleResultDto> RuleResultsAsync(
        string workflow, string rule, string? terminal, string? filters, DateTimeOffset? from, DateTimeOffset? to, int items, int groups,
        CancellationToken ct) =>
        await GetAsync(Url("/api/v1/rules/results",
            ("workflow", await InDomainAsync(workflow, ct).ConfigureAwait(false)), ("rule", rule), ("terminal", terminal), ("filters", filters),
            ("from", from is { } f ? Time(f) : null), ("to", to is { } t ? Time(t) : null), ("items", Num(items)), ("groups", Num(groups))),
            Json.RuleResultDto, ct).ConfigureAwait(false);

    public async Task<RuleDurationSeriesDto> RuleDurationsAsync(
        string workflow, string rule, string? terminal, string? outcome, DateTimeOffset from, DateTimeOffset to, int buckets, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/rules/durations",
            ("workflow", await InDomainAsync(workflow, ct).ConfigureAwait(false)), ("rule", rule), ("terminal", terminal), ("outcome", outcome),
            ("from", Time(from)), ("to", Time(to)), ("buckets", Num(buckets))),
            Json.RuleDurationSeriesDto, ct).ConfigureAwait(false);

    /// <summary>Instances per time bucket of their first step, split by outcome or terminal (the shape of the row histogram).</summary>
    public async Task<RowHistogramDto> RuleHistogramAsync(
        string workflow, string rule, string? terminal, string? outcome, DateTimeOffset from, DateTimeOffset to, int buckets,
        string? by, int maxSeries, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/rules/histogram",
            ("workflow", await InDomainAsync(workflow, ct).ConfigureAwait(false)), ("rule", rule), ("terminal", terminal), ("outcome", outcome),
            ("from", Time(from)), ("to", Time(to)), ("buckets", Num(buckets)), ("by", by), ("maxSeries", Num(maxSeries))),
            Json.RowHistogramDto, ct).ConfigureAwait(false);

    /// <summary>The numbers behind the portal's Overview, counted back from <paramref name="at"/> (fbmcp-c's clock when null).</summary>
    public async Task<OverviewDto> OverviewAsync(DateTimeOffset? at, string? workflow, CancellationToken ct)
    {
        if (workflow is not null)
        {
            await InDomainAsync(workflow, ct).ConfigureAwait(false);
        }
        OverviewDto o = await GetAsync(Url("/api/v1/overview", ("at", at is { } a ? Time(a) : null), ("workflow", workflow)), Json.OverviewDto, ct).ConfigureAwait(false);
        return await DomainIdsAsync(ct).ConfigureAwait(false) is { } ids ? o with { Workflows = [.. o.Workflows.Where(w => ids.Contains(w.Workflow))] } : o;
    }

    /// <summary>
    /// A date-range report (fbmcp-c docs/features/reports.md). Passed through as JSON: the report's shape belongs to
    /// fbmcp-c, and this server only adds the range and links around it.
    /// </summary>
    public async Task<JsonObject> ReportAsync(
        string workflow, DateOnly from, DateOnly to, DateOnly? compareFrom, DateOnly? compareTo, string? granularity, int top, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/reports",
            ("workflow", await InDomainAsync(workflow, ct).ConfigureAwait(false)), ("from", Day(from)), ("to", Day(to)), ("compareFrom", compareFrom is { } cf ? Day(cf) : null),
            ("compareTo", compareTo is { } cto ? Day(cto) : null), ("granularity", granularity), ("top", Num(top))), Json.JsonObject, ct).ConfigureAwait(false);

    public async Task<PageOf<RowDto>> RowsAsync(RowFilter f, int pageSize, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/rows", [.. Filter(await RowsInDomainAsync(f, ct).ConfigureAwait(false)), ("page", "1"), ("pageSize", Num(pageSize))]),
            Json.PageOfRowDto, ct).ConfigureAwait(false);

    public async Task<RowDto> RowAsync(long id, CancellationToken ct)
    {
        RowDto row = await GetAsync($"/api/v1/rows/{id.ToString(CultureInfo.InvariantCulture)}", Json.RowDto, ct).ConfigureAwait(false);
        if (await DomainIdsAsync(ct).ConfigureAwait(false) is { } ids && !ids.Contains(row.Workflow))
        {
            throw new OperatorApiException(HttpStatusCode.NotFound, $"Row {id} is not in the {scope!.Domain} domain.");
        }
        return row;
    }

    public async Task<RowHistogramDto> HistogramAsync(RowFilter f, int buckets, string? by, int maxSeries, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/rows/histogram",
            [.. Filter(await RowsInDomainAsync(f, ct).ConfigureAwait(false)), ("buckets", Num(buckets)), ("by", by), ("maxSeries", Num(maxSeries))]),
            Json.RowHistogramDto, ct).ConfigureAwait(false);

    public async Task<RowSeriesDto> SeriesAsync(RowFilter f, string attr, int buckets, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/rows/series",
            [.. Filter(await RowsInDomainAsync(f, ct).ConfigureAwait(false)), ("attr", attr), ("buckets", Num(buckets))]),
            Json.RowSeriesDto, ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<RowAttrDto>> AttrsAsync(RowFilter f, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/rows/attrs", Filter(await RowsInDomainAsync(f with { Text = null, Attrs = null }, ct).ConfigureAwait(false))),
            Json.ListRowAttrDto, ct).ConfigureAwait(false);

    /// <summary>The newest runs; on a domain endpoint without a workflow, only the domain's runs among them.</summary>
    public async Task<PageOf<RunDto>> RunsAsync(string? workflowId, string? agentId, int pageSize, CancellationToken ct)
    {
        if (workflowId is not null)
        {
            await InDomainAsync(workflowId, ct).ConfigureAwait(false);
        }
        PageOf<RunDto> p = await GetAsync(Url("/api/v1/runs",
            ("workflowId", workflowId), ("agentId", agentId), ("page", "1"), ("pageSize", Num(pageSize))), Json.PageOfRunDto, ct).ConfigureAwait(false);
        if (workflowId is not null || await DomainIdsAsync(ct).ConfigureAwait(false) is not { } ids)
        {
            return p;
        }
        RunDto[] mine = [.. p.Items.Where(r => ids.Contains(r.WorkflowId))];
        return p with { Items = mine, Total = mine.Length };
    }

    public async Task<RunDetailDto> RunAsync(string runId, CancellationToken ct)
    {
        RunDetailDto run = await GetAsync($"/api/v1/runs/{Uri.EscapeDataString(runId)}", Json.RunDetailDto, ct).ConfigureAwait(false);
        if (await DomainIdsAsync(ct).ConfigureAwait(false) is { } ids && !ids.Contains(run.Run.WorkflowId))
        {
            throw new OperatorApiException(HttpStatusCode.NotFound, $"Run {runId} is not in the {scope!.Domain} domain.");
        }
        return run;
    }

    /// <summary>The agents; on a domain endpoint only those that run a workflow of the domain, listing only those workflows.</summary>
    public async Task<IReadOnlyList<AgentDto>> AgentsAsync(CancellationToken ct)
    {
        IReadOnlyList<AgentDto> agents = await GetAsync("/api/v1/agents", Json.ListAgentDto, ct).ConfigureAwait(false);
        if (await DomainIdsAsync(ct).ConfigureAwait(false) is not { } ids)
        {
            return agents;
        }
        return [.. agents
            .Select(a => a with { Workflows = [.. (a.Workflows ?? []).Where(ids.Contains)] })
            .Where(a => a.Workflows!.Count > 0)];
    }

    /// <summary>The domain's workflow ids; null on the all-domains endpoint. Read once per HTTP request.</summary>
    private async Task<HashSet<string>?> DomainIdsAsync(CancellationToken ct)
    {
        if (scope?.Domain is null)
        {
            return null;
        }
        if (scope.Ids is { } cached)
        {
            return cached;
        }
        HashSet<string> ids = new((await ListWorkflowsAsync(ct).ConfigureAwait(false)).Select(w => w.Id), StringComparer.Ordinal);
        scope.Ids = ids;
        return ids;
    }

    /// <summary>
    /// Keeps a workflow argument (one id, or several separated by commas) inside the domain. Null means every workflow,
    /// which on a domain endpoint is every workflow of the domain. On the all-domains endpoint it is passed on as given.
    /// </summary>
    private async Task<string?> InDomainAsync(string? workflow, CancellationToken ct)
    {
        if (await DomainIdsAsync(ct).ConfigureAwait(false) is not { } ids)
        {
            return workflow;
        }
        string[] asked = [.. (workflow ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        if (asked.Length == 0)
        {
            return ids.Count > 0
                ? string.Join(',', ids.Order(StringComparer.Ordinal))
                : throw new OperatorApiException(HttpStatusCode.NotFound, $"The {scope!.Domain} domain has no workflows yet.");
        }
        foreach (string id in asked)
        {
            if (!ids.Contains(id))
            {
                throw new OperatorApiException(HttpStatusCode.NotFound,
                    $"Workflow '{id}' is not in the {scope!.Domain} domain. Call list_workflows for this domain's workflows.");
            }
        }
        return workflow;
    }

    private async Task<RowFilter> RowsInDomainAsync(RowFilter f, CancellationToken ct) =>
        f with { Workflow = await InDomainAsync(f.Workflow, ct).ConfigureAwait(false) };

    /// <summary>Checks every workflow a request body names (<c>workflow</c>, <c>workflows</c>, <c>dimensionWorkflow</c>, at any depth).</summary>
    private async Task BodyInDomainAsync(JsonNode? node, CancellationToken ct)
    {
        if (scope?.Domain is null)
        {
            return;
        }
        switch (node)
        {
            case JsonObject o:
                foreach ((string key, JsonNode? value) in o)
                {
                    if (key is "workflow" or "workflows" or "dimensionWorkflow")
                    {
                        foreach (string id in Strings(value))
                        {
                            await InDomainAsync(id, ct).ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        await BodyInDomainAsync(value, ct).ConfigureAwait(false);
                    }
                }
                break;
            case JsonArray a:
                foreach (JsonNode? item in a)
                {
                    await BodyInDomainAsync(item, ct).ConfigureAwait(false);
                }
                break;
        }
    }

    private static IEnumerable<string> Strings(JsonNode? value) => value switch
    {
        JsonValue v when v.TryGetValue(out string? s) && !string.IsNullOrWhiteSpace(s) => [s],
        JsonArray a => a.SelectMany(Strings),
        _ => [],
    };

    private async Task<T> GetAsync<T>(string relativeUrl, JsonTypeInfo<T> type, CancellationToken ct)
    {
        using HttpResponseMessage response = await http.GetAsync(new Uri(relativeUrl, UriKind.Relative), ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw new OperatorApiException(response.StatusCode, Describe(response.StatusCode, body));
        }
        Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            return await JsonSerializer.DeserializeAsync(stream, type, ct).ConfigureAwait(false)
                ?? throw new OperatorApiException(response.StatusCode, "fbmcp-c answered with an empty body.");
        }
    }

    private static string Describe(HttpStatusCode status, string body)
    {
        string what = status switch
        {
            HttpStatusCode.Unauthorized => "fbmcp-c did not accept the sign-in",
            HttpStatusCode.Forbidden => "the signed-in user lacks the role fbmcp-c needs for this (viewer)",
            HttpStatusCode.NotFound => "fbmcp-c has no such item",
            HttpStatusCode.BadRequest => "fbmcp-c refused the query",
            HttpStatusCode.ServiceUnavailable => "fbmcp-c is not ready (it may be starting, or its license is not usable)",
            _ => "fbmcp-c answered with an error",
        };
        string detail = ProblemText(body);
        return detail.Length > 0
            ? $"{what} ({(int)status}): {detail}"
            : $"{what} ({(int)status}).";
    }

    private static string ProblemText(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return "";
        }
        try
        {
            ProblemDto? p = JsonSerializer.Deserialize(body, Json.ProblemDto);
            if (p is null)
            {
                return "";
            }
            var sb = new StringBuilder(p.Detail ?? p.Title ?? "");
            foreach ((string field, string[] messages) in p.Errors ?? [])
            {
                sb.Append(sb.Length > 0 ? "; " : "").Append(field).Append(": ").Append(string.Join(", ", messages));
            }
            return sb.ToString();
        }
        catch (JsonException)
        {
            return "";
        }
    }

    private static (string, string?)[] Filter(RowFilter f) =>
    [
        ("runId", f.RunId), ("workflow", f.Workflow), ("terminal", f.Terminal), ("archive", f.Archive), ("file", f.File),
        ("from", f.AnyTime ? null : Time(f.From)), ("to", f.AnyTime ? null : Time(f.To)), ("text", f.Text), ("attrs", f.Attrs), ("rule", f.Rule),
    ];

    internal static string Url(string path, params (string Name, string? Value)[] query)
    {
        var sb = new StringBuilder(path);
        char sep = '?';
        foreach ((string name, string? value) in query)
        {
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }
            sb.Append(sep).Append(name).Append('=').Append(Uri.EscapeDataString(value));
            sep = '&';
        }
        return sb.ToString();
    }

    private static string Time(DateTimeOffset t) => TimeRange.Iso(t);

    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Num(int n) => n.ToString(CultureInfo.InvariantCulture);

    public Task<JsonNode> MonitoringStatusAsync(string? workspace, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(workspace)
            ? GetAsync("/api/v1/monitoring/status", Json.JsonNode, ct)
            : GetAsync($"/api/v1/monitoring/{Uri.EscapeDataString(workspace.Trim())}/status", Json.JsonNode, ct);

    public Task<JsonNode> AlertsAsync(string? workspace, string? state, string? severity, string? entity, string? workflow, string? q, int limit, CancellationToken ct) =>
        GetAsync(Url("/api/v1/alerts",
            ("workspace", workspace), ("state", state), ("severity", severity), ("entity", entity),
            ("workflowId", workflow), ("q", q), ("limit", Num(limit))), Json.JsonNode, ct);

    public Task<JsonNode> AlertAsync(string alertId, CancellationToken ct) =>
        GetAsync($"/api/v1/alerts/{Uri.EscapeDataString(alertId)}", Json.JsonNode, ct);

    public Task<JsonNode> TracesAsync(string? workspace, string? service, bool? hasError, string? from, string? to, int limit, CancellationToken ct) =>
        GetAsync(Url("/api/v1/traces",
            ("workspace", workspace), ("service", service), ("hasError", hasError is true ? "true" : hasError is false ? "false" : null),
            ("from", from), ("to", to), ("limit", Num(limit))), Json.JsonNode, ct);

    public Task<JsonNode> TraceAsync(string traceId, CancellationToken ct) =>
        GetAsync($"/api/v1/traces/{Uri.EscapeDataString(traceId)}", Json.JsonNode, ct);

    public Task<JsonNode> TopologyAsync(string? workspace, string? from, string? to, CancellationToken ct) =>
        GetAsync(Url("/api/v1/topology", ("workspace", workspace), ("from", from), ("to", to)), Json.JsonNode, ct);

    public Task<JsonNode> AnalyzeRootCauseAsync(string workspace, string target, string? from, string? to, CancellationToken ct) =>
        GetAsync(Url("/api/v1/topology/rca", ("workspace", workspace), ("target", target), ("from", from), ("to", to)), Json.JsonNode, ct);

    public Task<JsonNode> ChangeEventsAsync(string? workspace, string? from, string? to, int limit, CancellationToken ct) =>
        GetAsync(Url("/api/v1/events/changes", ("workspace", workspace), ("from", from), ("to", to), ("limit", Num(limit))), Json.JsonNode, ct);

    public Task<JsonNode> RowPatternsAsync(string? workflow, string? terminal, string? from, string? to, int limit, CancellationToken ct) =>
        GetAsync(Url("/api/v1/rows/patterns", ("workflow", workflow), ("terminal", terminal), ("from", from), ("to", to), ("limit", Num(limit))), Json.JsonNode, ct);

    public async Task<string> ExportReportMarkdownAsync(Guid reportId, CancellationToken ct)
    {
        using HttpResponseMessage response = await http.GetAsync(
            new Uri($"/api/v1/report-documents/{reportId}/export?format=md", UriKind.Relative), ct).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new OperatorApiException(response.StatusCode, Describe(response.StatusCode, body));
        }
        return body;
    }
}
