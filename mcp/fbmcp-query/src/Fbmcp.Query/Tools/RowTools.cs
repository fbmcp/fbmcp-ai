// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text.Json.Nodes;
using Fbmcp.Query.Api;
using ModelContextProtocol.Server;
using static Fbmcp.Query.Tools.ToolSupport;

namespace Fbmcp.Query.Tools;

internal sealed record PeakOut(string At, long Count);

internal sealed record TimelineSeriesOut(string? Key, long Total, PeakOut? Peak, IReadOnlyList<long> Counts);

internal sealed record TimelineOut(
    RangeOut Range, string Start, int BucketSeconds, int Buckets, long Total, string? SplitBy,
    IReadOnlyList<TimelineSeriesOut> Series, string? Link, string Note);

internal sealed record RowOut(
    long Id, string? Ts, string Workflow, string Terminal, string Archive, string File, long Line,
    JsonObject? Attrs, string Raw, string RunId, IReadOnlyList<string>? Masked);

internal sealed record RowsOut(RangeOut Range, int Total, int Shown, IReadOnlyList<RowOut> Rows, string? Link, string Note);

internal sealed record AttrOut(string Attr, long Count, double Min, double Max);

internal sealed record AttrsOut(RangeOut Range, IReadOnlyList<AttrOut> Attributes, string Note);

internal sealed record AttrSeriesOut(
    RangeOut Range, string Attr, string Start, int BucketSeconds, long Total, IReadOnlyList<long> Counts,
    IReadOnlyList<double?> Min, IReadOnlyList<double?> Max, IReadOnlyList<double?> Avg, string Note);

/// <summary>
/// Questions answered from the matched rows themselves: when things happened, and what the log lines say. These read
/// the segment store in fbmcp-c, so they are slower than <see cref="SummaryTools"/> and their answers are capped.
/// </summary>
[McpServerToolType]
internal sealed class RowTools(OperatorClient api, PortalLinks links, TimeProvider clock)
{
    private const int RawPreview = 400;
    private const int RawFull = 8000;

    private const string FilterHelpText = "Text the raw log line contains, ignoring case.";
    private const string AttrsHelp = "Exact attribute values as a JSON object, for example {\"level\":\"12\",\"module\":\"CEH\"}.";
    private const string WorkflowHelp = WorkflowsHelp + " Empty: all workflows.";
    private const string RuleHelp =
        "A rule name from list_rules (needs workflow): read that rule's cases instead of matched lines (not for condition rules: use rule_results). Each case has " +
        "outcome, duration_ms and the steps' attributes, so attrs={\"outcome\":\"failed\"} finds the failed ones.";

    [McpServerTool(Name = "match_timeline", Title = "Matches over time", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Counts matched log lines per time bucket over a range, optionally split by terminal, workflow, archive or " +
        "file. Use it for 'when did the errors spike' or 'hour by hour on terminal X'. Each series reports its peak bucket.")]
    public Task<TimelineOut> MatchTimeline(
        [Description(WorkflowHelp)] string? workflow = null,
        [Description("Only this terminal id.")] string? terminal = null,
        [Description(FilterHelpText)] string? text = null,
        [Description(AttrsHelp)] string? attrs = null,
        [Description(RuleHelp)] string? rule = null,
        [Description(TimeRange.RangeHelp)] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("At most this many buckets, 1-500 (default 48). The width is picked from a fixed ladder (1 s ... 7 days).")] int buckets = 48,
        [Description("Split into series by terminal, workflow, archive or file. Empty: one series.")] string? splitBy = null,
        [Description("Most series, 1-20 (default 8). Smaller ones are added up into one series with a null key.")] int maxSeries = 8,
        CancellationToken ct = default) => Run(async () =>
    {
        int b = Clamp(buckets, 1, 500, "buckets");
        int s = Clamp(maxSeries, 1, 20, "maxSeries");
        string? split = Blank(splitBy)?.ToLowerInvariant();
        if (split is not null and not ("terminal" or "workflow" or "archive" or "file"))
        {
            throw new ArgumentException("'splitBy' must be terminal, workflow, archive, file or empty.");
        }
        TimeRange r = TimeRange.Resolve(range, from, to, clock);
        RowFilter f = new(Workflows(workflow), Blank(terminal), null, null, Blank(text), Attrs(attrs), r.From, r.To, Rule: RuleOf(workflow, rule));
        RowHistogramDto h = await api.HistogramAsync(f, b, split, s, ct).ConfigureAwait(false);

        List<TimelineSeriesOut> series = [.. h.Series.Select(x => new TimelineSeriesOut(x.Key, x.Total, Peak(h, x.Counts), x.Counts))];
        return new TimelineOut(RangeOut.Of(r), TimeRange.Iso(h.Start), h.BucketSeconds, h.Buckets, h.Total, split, series,
            f.Rule is null
                ? await links.Look(f.Workflow, r, ct, f.Terminal, f.Text, f.Attrs, dim: "@time", dim2: split == "terminal" ? "@source" : null).ConfigureAwait(false)
                : await links.Dashboard(f.Workflow, r, f.Terminal, ct).ConfigureAwait(false),
            (f.Rule is null ? "Bucket i starts at start + i * bucketSeconds. Counts are matched log lines." :
                "Bucket i starts at start + i * bucketSeconds. Counts are the rule's flows, by the time of their first step.") + " A series without a key adds up everything outside the top maxSeries.");
    });

    [McpServerTool(Name = "search_rows", Title = "Search matched log lines", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists matched log lines, newest first, with their terminal, file, line number and parsed attributes. Use it " +
        "to show examples or find the lines behind a count. Raw lines are shortened; get_row returns one in full.")]
    public Task<RowsOut> SearchRows(
        [Description(WorkflowHelp)] string? workflow = null,
        [Description("Only this terminal id.")] string? terminal = null,
        [Description(FilterHelpText)] string? text = null,
        [Description(AttrsHelp)] string? attrs = null,
        [Description(RuleHelp)] string? rule = null,
        [Description("Only rows from this archive file name.")] string? archive = null,
        [Description("Only rows from this file inside the archive.")] string? file = null,
        [Description(TimeRange.RangeHelp)] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("Most rows to return, 1-50 (default 20).")] int limit = 20,
        [Description("true: every row, with or without a time; range, from and to are ignored. Use it for a " +
            "workflow whose dataset shape is 'records' (one row per thing, no time).")] bool anyTime = false,
        CancellationToken ct = default) => Run(async () =>
    {
        int n = Clamp(limit, 1, 50, "limit");
        TimeRange r = TimeRange.Resolve(range, from, to, clock);
        RowFilter f = new(Workflows(workflow), Blank(terminal), Blank(archive), Blank(file), Blank(text), Attrs(attrs), r.From, r.To, Rule: RuleOf(workflow, rule), AnyTime: anyTime);
        PageOf<RowDto> page = await api.RowsAsync(f, n, ct).ConfigureAwait(false);
        List<RowOut> rows = [.. page.Items.Select(x => Row(x, RawPreview))];
        string note = f.Text is not null || f.Attrs is not null
            ? "total is counted up to 10,000 when text or attrs filters are used."
            : "total is exact.";
        if (anyTime) note += " anyTime: rows of every time, and rows with none; range is not applied.";
        if (rows.Any(x => x.Masked is not null)) note += " ••• is a personal value hidden from this user; masked names the fields.";
        // A rule's cases have fields of their own (outcome), which are no filters of the portal's rows.
        TimeRange? shown = anyTime ? null : r;
        string? link = f.Rule is null
            ? await links.Look(f.Workflow, shown, ct, f.Terminal, f.Text, f.Attrs).ConfigureAwait(false)
            : await links.Dashboard(f.Workflow, shown, f.Terminal, ct).ConfigureAwait(false);
        return new RowsOut(RangeOut.Of(r), page.Total, rows.Count, rows, link, note);
    });

    [McpServerTool(Name = "get_row", Title = "Get one log line", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns one matched log line in full, by the id search_rows gave.")]
    public Task<RowOut> GetRow(
        [Description("Row id from search_rows.")] long id,
        CancellationToken ct = default) => Run(async () => Row(await api.RowAsync(id, ct).ConfigureAwait(false), RawFull));

    [McpServerTool(Name = "numeric_attributes", Title = "Numeric attributes", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists the attributes of matched rows that hold numbers (for example duration_ms), with how many values and " +
        "their min and max. Use it before attribute_series, so attribute names are not guessed.")]
    public Task<AttrsOut> NumericAttributes(
        [Description(WorkflowHelp)] string? workflow = null,
        [Description("Only this terminal id.")] string? terminal = null,
        [Description(RuleHelp)] string? rule = null,
        [Description(TimeRange.RangeHelp)] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        CancellationToken ct = default) => Run(async () =>
    {
        TimeRange r = TimeRange.Resolve(range, from, to, clock);
        RowFilter f = new(Workflows(workflow), Blank(terminal), null, null, null, null, r.From, r.To, Rule: RuleOf(workflow, rule));
        IReadOnlyList<RowAttrDto> found = await api.AttrsAsync(f, ct).ConfigureAwait(false);
        return new AttrsOut(RangeOut.Of(r), [.. found.Select(a => new AttrOut(a.Attr, a.Count, a.Min, a.Max))],
            found.Count == 0 ? "No numeric attributes in this range." : "Most values first.");
    });

    [McpServerTool(Name = "attribute_series", Title = "Numeric attribute over time", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("A numeric attribute per time bucket: count, min, max and average. Find attribute names with numeric_attributes.")]
    public Task<AttrSeriesOut> AttributeSeries(
        [Description("Attribute name from numeric_attributes.")] string attr,
        [Description(WorkflowHelp)] string? workflow = null,
        [Description("Only this terminal id.")] string? terminal = null,
        [Description(FilterHelpText)] string? text = null,
        [Description(AttrsHelp)] string? attrs = null,
        [Description(RuleHelp)] string? rule = null,
        [Description(TimeRange.RangeHelp)] string? range = null,
        [Description(TimeRange.FromHelp)] string? from = null,
        [Description(TimeRange.ToHelp)] string? to = null,
        [Description("At most this many buckets, 1-500 (default 48).")] int buckets = 48,
        CancellationToken ct = default) => Run(async () =>
    {
        string a = Blank(attr) ?? throw new ArgumentException("'attr' is required. Call numeric_attributes to find one.");
        int b = Clamp(buckets, 1, 500, "buckets");
        TimeRange r = TimeRange.Resolve(range, from, to, clock);
        RowFilter f = new(Workflows(workflow), Blank(terminal), null, null, Blank(text), Attrs(attrs), r.From, r.To, Rule: RuleOf(workflow, rule));
        RowSeriesDto s = await api.SeriesAsync(f, a, b, ct).ConfigureAwait(false);
        return new AttrSeriesOut(RangeOut.Of(r), a, TimeRange.Iso(s.Start), s.BucketSeconds, s.Total, s.Counts, s.Min, s.Max, s.Avg,
            "Bucket i starts at start + i * bucketSeconds. Empty buckets have count 0 and null values.");
    });

    /// <summary>A rule needs one workflow: rule names are unique per workflow only.</summary>
    private static string? RuleOf(string? workflow, string? rule)
    {
        string? name = Blank(rule);
        if (name is not null && (Workflows(workflow) is not { } wf || wf.Contains(',', StringComparison.Ordinal)))
        {
            throw new ArgumentException("'rule' needs exactly one workflow: rule names are unique per workflow only. Call list_rules to find both.");
        }
        return name;
    }

    private static RowOut Row(RowDto x, int rawMax) => new(
        x.Id, x.Ts is { } t ? TimeRange.Iso(t) : null, x.Workflow, x.Terminal,
        string.IsNullOrEmpty(x.InnerArchive) ? x.Archive : $"{x.Archive} > {x.InnerArchive}", x.File, x.Line,
        Shorten(x.Attrs, rawMax), Truncate(x.Raw, rawMax), x.RunId, x.Masked is { Count: > 0 } m ? m : null);

    /// <summary>Copies the attributes with long text values shortened (a parsed attribute can hold most of the line).</summary>
    private static JsonObject? Shorten(JsonObject? attrs, int max)
    {
        if (attrs is null)
        {
            return null;
        }
        var copy = new JsonObject();
        foreach ((string key, JsonNode? value) in attrs)
        {
            copy[key] = value is JsonValue v && v.TryGetValue(out string? text)
                ? JsonValue.Create(Truncate(text, max))
                : value?.DeepClone();
        }
        return copy;
    }

    internal static PeakOut? Peak(RowHistogramDto h, IReadOnlyList<long> counts)
    {
        int best = -1;
        for (int i = 0; i < counts.Count; i++)
        {
            if (counts[i] > 0 && (best < 0 || counts[i] > counts[best]))
            {
                best = i;
            }
        }
        return best < 0 ? null : new PeakOut(TimeRange.Iso(h.Start.AddSeconds((double)best * h.BucketSeconds)), counts[best]);
    }
}
