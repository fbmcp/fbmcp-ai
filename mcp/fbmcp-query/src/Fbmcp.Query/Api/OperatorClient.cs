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
/// </summary>
internal sealed class OperatorClient(HttpClient http)
{
    public const string HttpClientName = "fbmcp-c";

    // fbmcp-c clamps pageSize to 1-500 (OperatorDtos.cs PageQuery).
    public const int MaxPageSize = 500;

    private static QueryJsonContext Json => QueryJsonContext.Default;

    public async Task<IReadOnlyList<WorkflowDto>> ListWorkflowsAsync(CancellationToken ct)
    {
        var all = new List<WorkflowDto>();
        for (int page = 1; ; page++)
        {
            PageOf<WorkflowDto> p = await GetAsync(
                Url("/api/v1/workflows", ("page", Num(page)), ("pageSize", Num(MaxPageSize))), Json.PageOfWorkflowDto, ct).ConfigureAwait(false);
            all.AddRange(p.Items);
            if (p.Items.Count == 0 || all.Count >= p.Total)
            {
                return all;
            }
        }
    }

    public Task<RevisionDto> GetWorkflowAsync(string workflowId, CancellationToken ct) =>
        GetAsync($"/api/v1/workflows/{Uri.EscapeDataString(workflowId)}", Json.RevisionDto, ct);

    public async Task<IReadOnlyList<SummaryTotalDto>> SummaryTotalsAsync(
        string? workflow, string? terminal, DateTimeOffset? from, DateTimeOffset? to, string by, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/summaries/totals",
            ("workflow", workflow), ("terminal", terminal), ("from", from is { } f ? Time(f) : null), ("to", to is { } t ? Time(t) : null), ("by", by)),
            Json.ListSummaryTotalDto, ct).ConfigureAwait(false);

    /// <summary>One page of a range's category values, most matches first; a category keeps every value.</summary>
    public Task<PageOf<CategoryTotalDto>> CategoriesAsync(
        string workflow, string? name, string? search, DateTimeOffset from, DateTimeOffset to, int page, int pageSize, CancellationToken ct) =>
        GetAsync(Url("/api/v1/categories",
            ("workflow", workflow), ("name", name), ("search", search), ("from", Time(from)), ("to", Time(to)),
            ("page", Num(page)), ("pageSize", Num(pageSize))),
            Json.PageOfCategoryTotalDto, ct);

    /// <summary>A dataset measure per value of one dimension (fbmcp-c docs/features/measures.md); days null for every row.</summary>
    public Task<PageOf<MeasureTotalDto>> MeasuresAsync(
        string workflow, string dimension, string measure, DateOnly? from, DateOnly? to, string? search, string sort, bool desc,
        int page, int pageSize, CancellationToken ct) =>
        GetAsync(Url("/api/v1/measures",
            ("workflow", workflow), ("dimension", dimension), ("measure", measure),
            ("from", from is { } f ? Day(f) : null), ("to", to is { } t ? Day(t) : null), ("search", search),
            ("sort", sort), ("desc", desc ? "true" : "false"), ("page", Num(page)), ("pageSize", Num(pageSize))),
            Json.PageOfMeasureTotalDto, ct);

    /// <summary>Workflows side by side by subject, with the stats per value of a dimension column (docs/features/measures.md); a read, sent as a POST.</summary>
    public async Task<JoinDto> JoinAsync(JsonObject request, CancellationToken ct)
    {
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
            ("workflow", workflow), ("name", name), ("from", Time(from)), ("to", Time(to)), ("maxSeries", Num(maxSeries)), ("by", "day")),
            Json.ListCategorySeriesDto, ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<RuleDto>> RulesAsync(string? workflow, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/rules", ("workflow", workflow)), Json.ListRuleDto, ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<RuleTotalDto>> RuleTotalsAsync(
        string workflow, string? rule, string? terminal, string? outcome, DateTimeOffset from, DateTimeOffset to, string by, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/rules/totals",
            ("workflow", workflow), ("rule", rule), ("terminal", terminal), ("outcome", outcome),
            ("from", Time(from)), ("to", Time(to)), ("by", by)),
            Json.ListRuleTotalDto, ct).ConfigureAwait(false);

    public Task<RuleDurationSeriesDto> RuleDurationsAsync(
        string workflow, string rule, string? terminal, string? outcome, DateTimeOffset from, DateTimeOffset to, int buckets, CancellationToken ct) =>
        GetAsync(Url("/api/v1/rules/durations",
            ("workflow", workflow), ("rule", rule), ("terminal", terminal), ("outcome", outcome),
            ("from", Time(from)), ("to", Time(to)), ("buckets", Num(buckets))),
            Json.RuleDurationSeriesDto, ct);

    /// <summary>Instances per time bucket of their first step, split by outcome or terminal (the shape of the row histogram).</summary>
    public Task<RowHistogramDto> RuleHistogramAsync(
        string workflow, string rule, string? terminal, string? outcome, DateTimeOffset from, DateTimeOffset to, int buckets,
        string? by, int maxSeries, CancellationToken ct) =>
        GetAsync(Url("/api/v1/rules/histogram",
            ("workflow", workflow), ("rule", rule), ("terminal", terminal), ("outcome", outcome),
            ("from", Time(from)), ("to", Time(to)), ("buckets", Num(buckets)), ("by", by), ("maxSeries", Num(maxSeries))),
            Json.RowHistogramDto, ct);

    /// <summary>The numbers behind the portal's Overview, counted back from <paramref name="at"/> (fbmcp-c's clock when null).</summary>
    public Task<OverviewDto> OverviewAsync(DateTimeOffset? at, string? workflow, CancellationToken ct) =>
        GetAsync(Url("/api/v1/overview", ("at", at is { } a ? Time(a) : null), ("workflow", workflow)), Json.OverviewDto, ct);

    /// <summary>
    /// A date-range report (fbmcp-c docs/features/reports.md). Passed through as JSON: the report's shape belongs to
    /// fbmcp-c, and this server only adds the range and links around it.
    /// </summary>
    public Task<JsonObject> ReportAsync(
        string workflow, DateOnly from, DateOnly to, DateOnly? compareFrom, DateOnly? compareTo, string? granularity, int top, CancellationToken ct) =>
        GetAsync(Url("/api/v1/reports",
            ("workflow", workflow), ("from", Day(from)), ("to", Day(to)), ("compareFrom", compareFrom is { } cf ? Day(cf) : null),
            ("compareTo", compareTo is { } cto ? Day(cto) : null), ("granularity", granularity), ("top", Num(top))), Json.JsonObject, ct);

    public Task<PageOf<RowDto>> RowsAsync(RowFilter f, int pageSize, CancellationToken ct) =>
        GetAsync(Url("/api/v1/rows", [.. Filter(f), ("page", "1"), ("pageSize", Num(pageSize))]), Json.PageOfRowDto, ct);

    public Task<RowDto> RowAsync(long id, CancellationToken ct) =>
        GetAsync($"/api/v1/rows/{id.ToString(CultureInfo.InvariantCulture)}", Json.RowDto, ct);

    public Task<RowHistogramDto> HistogramAsync(RowFilter f, int buckets, string? by, int maxSeries, CancellationToken ct) =>
        GetAsync(Url("/api/v1/rows/histogram",
            [.. Filter(f), ("buckets", Num(buckets)), ("by", by), ("maxSeries", Num(maxSeries))]), Json.RowHistogramDto, ct);

    public Task<RowSeriesDto> SeriesAsync(RowFilter f, string attr, int buckets, CancellationToken ct) =>
        GetAsync(Url("/api/v1/rows/series", [.. Filter(f), ("attr", attr), ("buckets", Num(buckets))]), Json.RowSeriesDto, ct);

    public async Task<IReadOnlyList<RowAttrDto>> AttrsAsync(RowFilter f, CancellationToken ct) =>
        await GetAsync(Url("/api/v1/rows/attrs", Filter(f with { Text = null, Attrs = null })), Json.ListRowAttrDto, ct).ConfigureAwait(false);

    public Task<PageOf<RunDto>> RunsAsync(string? workflowId, string? agentId, int pageSize, CancellationToken ct) =>
        GetAsync(Url("/api/v1/runs",
            ("workflowId", workflowId), ("agentId", agentId), ("page", "1"), ("pageSize", Num(pageSize))), Json.PageOfRunDto, ct);

    public Task<RunDetailDto> RunAsync(string runId, CancellationToken ct) =>
        GetAsync($"/api/v1/runs/{Uri.EscapeDataString(runId)}", Json.RunDetailDto, ct);

    public async Task<IReadOnlyList<AgentDto>> AgentsAsync(CancellationToken ct) =>
        await GetAsync("/api/v1/agents", Json.ListAgentDto, ct).ConfigureAwait(false);

    public Task<MeDto> MeAsync(CancellationToken ct) => GetAsync("/api/v1/me", Json.MeDto, ct);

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
}
