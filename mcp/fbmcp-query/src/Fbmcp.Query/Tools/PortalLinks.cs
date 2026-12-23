// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Nodes;
using Fbmcp.Auth;
using Fbmcp.Query.Api;
using Microsoft.Extensions.Options;

namespace Fbmcp.Query.Tools;

/// <summary>
/// Links to the same view in the daph portal, so a person can check an answer: a workspace's dashboard
/// (<c>/w/{slug}</c>), with the question open in "Look closer" when the answer is a chart or a list of rows. The
/// parameters are those of daph's <c>workspaces/shared/drill-context.ts</c> and <c>look/look.ts</c>. Without one
/// dashboard that shows all the workflows asked, a link opens the list of workspaces.
/// </summary>
internal sealed class PortalLinks(IOptions<McpOptions> options, OperatorClient api)
{
    /// <summary>What Look closer calls "count the records" (<c>m</c>) and "no grouping" (<c>dim</c>).</summary>
    private const string None = "-";

    private readonly Uri? _portal = options.Value.PortalUrl;
    private PortalWorkspaces? _workspaces;

    /// <summary>The dashboard of the workflows (several ids separated by commas; null: every workflow).</summary>
    public async Task<string?> Dashboard(string? workflow, TimeRange? range, string? terminal, CancellationToken ct) =>
        _portal is null ? null : Link(await FindAsync(workflow, ct).ConfigureAwait(false), range, terminal, []);

    /// <summary>
    /// Look closer over the dashboard. <paramref name="range"/> null: every row, also those without a time. A
    /// <paramref name="dim"/> that is not a field Look closer can group by leaves only the dashboard.
    /// </summary>
    /// <param name="metric">A measure field; null counts the rows.</param>
    /// <param name="dim">What to group by: a field, <c>@time</c>, <c>@source</c>, "" for one figure, null for the portal's choice.</param>
    /// <param name="attrs">Exact attribute values as a JSON object.</param>
    /// <param name="contains">Only values of <paramref name="dim"/> that contain this text.</param>
    public async Task<string?> Look(
        string? workflow, TimeRange? range, CancellationToken ct, string? terminal = null, string? text = null, string? attrs = null,
        string? metric = null, string? agg = null, string? dim = null, string? dim2 = null, string? contains = null)
    {
        if (_portal is null)
        {
            return null;
        }
        PortalView? view = await FindAsync(workflow, ct).ConfigureAwait(false);
        if (view is null || view.Shown.Count == 0 || (dim is { Length: > 0 } && !view.Shown[0].CanGroupBy(dim)))
        {
            return Link(view, range, terminal, []);
        }
        // Look closer has filters of its own: the dashboard's do not reach it.
        var filters = new JsonArray();
        if (terminal is not null)
        {
            filters.Add(Filter("@source", "eq", terminal));
        }
        foreach ((string field, JsonNode? value) in attrs is null ? [] : JsonNode.Parse(attrs)!.AsObject())
        {
            filters.Add(Filter(field, "eq", value!.GetValue<string>()));
        }
        if (contains is not null && dim is { Length: > 0 })
        {
            filters.Add(Filter(dim, "contains", contains));
        }
        return Link(view, range, terminal,
        [
            ("look", string.Join(',', view.Shown.Select(w => w.Id))), ("m", metric ?? None), ("agg", metric is null ? null : agg),
            ("dim", dim is "" ? None : dim), ("dim2", dim2), ("flt", filters.Count > 0 ? filters.ToJsonString() : null), ("lq", text),
        ]);
    }

    /// <summary>The list of workspaces, whose first page shows what needs attention.</summary>
    public string? Overview() => _portal is null ? null : Base() + "/workspaces";

    /// <summary>A work item under Settings > Runs.</summary>
    public string? Run(string? workId) =>
        _portal is null || string.IsNullOrEmpty(workId) ? null : $"{Base()}/settings/runs/{Uri.EscapeDataString(workId)}";

    private string? Link(PortalView? view, TimeRange? range, string? terminal, (string, string?)[] look)
    {
        if (view is null)
        {
            return Overview();
        }
        bool entity = terminal is not null && view.Workspace.EntityIsSource;
        return OperatorClient.Url($"{Base()}/w/{view.Workspace.Slug}",
        [
            ("range", range is null ? "all" : null), ("from", range is null ? null : TimeRange.Iso(range.From)), ("to", range is null ? null : TimeRange.Iso(range.To)),
            ("wf", view.Picked ? string.Join(',', view.Shown.Select(w => w.Id)) : null),
            ("entity", entity ? terminal : null),
            // The value is escaped inside "f" too: daph splits it on ; = and |.
            ("f", terminal is null || entity ? null : $"{Uri.EscapeDataString("@source")}={Uri.EscapeDataString(terminal)}"),
            .. look,
        ]);
    }

    private static JsonObject Filter(string field, string op, string value) => new() { ["field"] = field, ["op"] = op, ["value"] = value };

    private async Task<PortalView?> FindAsync(string? workflow, CancellationToken ct)
    {
        if (_workspaces is null)
        {
            try
            {
                _workspaces = new PortalWorkspaces(await api.EveryWorkflowAsync(ct).ConfigureAwait(false));
            }
            catch (Exception e) when (e is OperatorApiException or AuthServiceException or HttpRequestException or JsonException
                || (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
                // The answer matters more than its link: without the list, links open the list of workspaces.
                _workspaces = new PortalWorkspaces([]);
            }
        }
        return _workspaces.Find(workflow, api.Domain);
    }

    private string Base() => _portal!.AbsoluteUri.TrimEnd('/');
}

/// <summary>A workspace and the asked workflows its dashboard can show.</summary>
/// <param name="Picked">False when every workflow was asked: the dashboard then shows all of its own.</param>
internal sealed record PortalView(PortalWorkspace Workspace, IReadOnlyList<PortalWorkflow> Shown, bool Picked);

/// <param name="EntityIsSource">Whether the dashboard's <c>entity</c> is the row's source (terminal), not a field such as a school.</param>
internal sealed record PortalWorkspace(string Slug, bool EntityIsSource);

/// <param name="RulesOnly">It runs rules and has no rows: the dashboard shows its rules, but cannot be narrowed to it.</param>
internal sealed record PortalWorkflow(string Id, string? Preset, string? Title, bool RulesOnly, bool SymbolIsSource, bool NamesPreset, JsonObject? Fields)
{
    /// <summary>Reads what daph's <c>core/dataset.ts</c> reads; a dashboard section without a known preset counts as none.</summary>
    public static PortalWorkflow Of(WorkflowDto w)
    {
        JsonObject? dash = w.Dataset?["dashboard"] as JsonObject;
        string? preset = Text(dash?["preset"]);
        if (!DomainScope.IsKnown(preset))
        {
            (dash, preset) = (null, null);
        }
        return new PortalWorkflow(w.Id, preset ?? w.Preset, Text(dash?["title"]), Text(dash?["role"]) == "rules",
            Text((dash?["slots"] as JsonObject)?["symbol"]) == "@source", preset is not null, w.Dataset?["fields"] as JsonObject);
    }

    public bool CanGroupBy(string dim) => dim is "@time" or "@source" ||
        Text(Fields?[dim] is JsonObject o ? o["role"] : Fields?[dim]) is "dimension" or "id";

    private static string? Text(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue(out string? s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
}

/// <summary>
/// The portal's workspaces, made from the workflow list as daph's <c>workspaces/shared/workspace-resolver.ts</c> makes
/// them: workflows with the same <c>dataset.dashboard.title</c> share one, a workflow without a title is its own.
/// It needs every workflow, in fbmcp-c's order, because two titles with the same slug are told apart by a number.
/// </summary>
internal sealed class PortalWorkspaces
{
    private readonly List<(PortalWorkflow Workflow, PortalWorkspace? Workspace)> _all = [];

    public PortalWorkspaces(IEnumerable<WorkflowDto> workflows)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (IGrouping<(bool, string), PortalWorkflow> bucket in workflows.Select(PortalWorkflow.Of).GroupBy(w => (w.Title is not null, w.Title ?? w.Id)))
        {
            // Rules alone make no workspace.
            PortalWorkspace? workspace = null;
            if (bucket.Any(w => !w.RulesOnly))
            {
                string name = Slug(bucket.Key.Item2), slug = name;
                for (int n = 2; !used.Add(slug); n++)
                {
                    slug = $"{name}-{n}";
                }
                string? preset = (bucket.FirstOrDefault(w => w.NamesPreset) ?? bucket.First()).Preset;
                workspace = new PortalWorkspace(slug, preset is null or "monitoring" || (preset == "financial" && bucket.Any(w => w.SymbolIsSource)));
            }
            _all.AddRange(bucket.Select(w => (w, workspace)));
        }
    }

    /// <summary>
    /// The one workspace that has all the workflows asked (ids separated by commas); null when there is none. Without
    /// ids, every workflow with rows is asked, on a domain endpoint every one of the domain.
    /// </summary>
    public PortalView? Find(string? workflow, string? domain)
    {
        string[]? ids = workflow?.Split(',');
        var asked = ids is null
            ? _all.Where(x => !x.Workflow.RulesOnly && (domain is null || x.Workflow.Preset == domain)).ToList()
            : _all.Where(x => ids.Contains(x.Workflow.Id, StringComparer.Ordinal)).ToList();
        if (asked.Count == 0 || (ids is not null && asked.Count < ids.Length) || asked[0].Workspace is not { } workspace || asked.Any(x => x.Workspace != workspace))
        {
            return null;
        }
        // In the order asked: Look closer reads the fields of the first one.
        PortalWorkflow[] shown = [.. asked.Select(x => x.Workflow).Where(w => !w.RulesOnly).OrderBy(w => ids is null ? 0 : Array.IndexOf(ids, w.Id))];
        return new PortalView(workspace, shown, ids is not null && shown.Length > 0);
    }

    /// <summary>daph's <c>slugifyWorkspace</c>.</summary>
    internal static string Slug(string title)
    {
        string s = string.Join('-', new string([.. title.ToLowerInvariant().Select(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) ? c : ' ')])
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return s.Length > 0 ? s : "workspace";
    }
}
