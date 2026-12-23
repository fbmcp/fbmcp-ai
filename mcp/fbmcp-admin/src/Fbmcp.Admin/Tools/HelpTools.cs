// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Reflection;
using System.Text.Json.Nodes;
using ModelContextProtocol.Server;
using static Fbmcp.Admin.Tools.ToolSupport;

namespace Fbmcp.Admin.Tools;

/// <summary>How to write a workflow config, or one section of it.</summary>
internal sealed record HelpOut(string Guide, IReadOnlyList<string> Sections, JsonNode? Schema);

/// <summary>
/// Explains the workflow config format, so a client needs no other server to write one. The schema is a copy of
/// fbmcp-w's docs/schema/workflow.schema.json; a test compares the two.
/// </summary>
[McpServerToolType]
internal sealed class HelpTools
{
    private const string SchemaResource = "workflow.schema.json";

    private static readonly Lazy<JsonObject> Schema = new(() =>
    {
        using Stream s = typeof(HelpTools).Assembly.GetManifestResourceStream(SchemaResource)
            ?? throw new InvalidOperationException($"{SchemaResource} is not in the assembly.");
        return JsonNode.Parse(s)!.AsObject();
    });

    private const string Overview = """
        A workflow config is one JSON object: schemaVersion 10, id (the workflow id), description, and these sections:
        - extract: which files to read. kind (zip, cab, zipWithCab, cabWithZip, cabWithCab, file, xlsx), folder,
          match {extensions, globs, recursive}.
        - parse: how a line becomes a time and attributes. parser, settings, options {encoding, multiline}, filter
          (the lines that become rows; {"none": true} when the workflow only has rules).
        - report: attributes (the ones kept as columns) and reporters. Copy the reporters of an existing workflow: they
          hold the address the agents send to.
        - terminal: where a file's terminal name comes from. source none, machineName, archiveName (with a regex
          "pattern" that has a (?<terminal>...) group) or archiveFile; onMissing {action: fail|value, value}.
        - rules: see workflow_help with section "rules".
        - dataset: how the portal reads and shows the rows. dashboard {preset, title, role} puts the workflow in a workspace.
        - summary, categories, derive, expand, bridge, source (an API or a database in place of files), audit.

        Parsers and their settings (values are strings):
        - pattern: pattern, such as "%{ts:iso8601} [%{level}] %{logger}: %{msg}"; multiline
        - jsonl, logfmt: time_keys
        - csv: delimiter, quote, header, quoted_newlines, columns, time_keys
        - xml: record_path, inherit, max_depth, time_keys
        - syslog: year
        - lines: none
        All but syslog and lines also take time_format, date_order (auto, dmy, mdy, ymd) and time_zone.

        Filters: a node has exactly one operator: all, none, timeRange {from, to}, contains, equals, prefix, exists,
        regex, and [...], or [...], not {...}. Text operators test the raw line, or the attribute named in "attribute";
        "caseInsensitive": true for text. Example:
        {"and":[{"attribute":"level","equals":"ERROR"},{"contains":"timeout","caseInsensitive":true}]}

        Call workflow_help with a section's name for its full JSON Schema.
        """;

    private const string Rules = """
        Rules are the config's "rules" section. Pick the kind by the question:
        - duration (rules.entries): how long from a start line to an end line? Exactly two required steps.
        - sequence (rules.entries): did the lines of one transaction come in the right order? 2 to 32 steps.
        - condition (rules.conditions): when was a stored value outside its limits? It reads the stored rows, not log lines.
        Counting lines is not a rule: parse.filter with the summary does that.

        An event rule (duration or sequence):
        {"name":"payment", "kind":"sequence", "by":["terminal","attrs.txn"], "within":"5m",
         "steps":[
           {"name":"start","filter":{"contains":"PAYMENT START"}},
           {"name":"auth","filter":{"attribute":"msg","regex":"AUTH (OK|DECLINED)"},"mode":"expected"},
           {"name":"error","filter":{"attribute":"level","equals":"ERROR"},"mode":"forbidden"},
           {"name":"end","filter":{"contains":"PAYMENT END"}}],
         "display":{"question":"Did payments go through?","caseOne":"payment","caseMany":"payments",
           "outcomes":{"completed":{"label":"Paid","tone":"good"},"failed":{"label":"Went wrong","tone":"bad"}}}}
        - name: lower-case letters, digits, _ and -. It is the rule's identity: keep it when the question changes.
        - by: which lines belong to one case: terminal, archive, file or attrs.<key>. Default ["terminal"]. Without a
          transaction id, two cases at the same time on one terminal get mixed.
        - within: the longest a case may last (500ms, 30s, 5m, 2h). Past it the outcome is timeout.
        - mode: required (the case waits for it; first and last step always are), expected (missing makes it failed),
          forbidden (seen makes it failed).
        - onRestart: when step 1 comes again in an open case: restart (default), parallel or ignore.
        - reportOpen: true keeps a case still open at the end of the files as open.
        - capture [{"step":"start","attr":"amount"}] copies attributes into the case.
        - outcomes: completed, failed, timeout, abandoned, open; each {label, tone: good|bad|neutral, hide}. Bad ones
          drive alerts. A completed outage is bad, a completed payment is good: always set the tones.
        - Every step line needs a time; lines without one are not used. Lines are put in time order, not file order.

        Event rules see every line, not only the ones parse.filter keeps. A change to them covers files read after the
        save; earlier files need a new run. Try them with test_workflow_config, and conditions with preview_rule.

        Where a new event rule goes: into the workflow that already reads these files. Its rows and counts do not change.
        """;

    [McpServerTool(Name = "workflow_help", Title = "How to write a workflow config or a rule", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "How a workflow config is written: its sections, the parsers, the filters and the rules. Call it before writing or " +
        "changing a config. Without 'section' it returns an overview; with one (for example rules or parse), that " +
        "section's JSON Schema too, and for rules a guide with an example.")]
    public static HelpOut WorkflowHelp(
        [Description("A top-level section of the config: rules, parse, extract, terminal, dataset, ... Empty: the overview.")] string? section = null)
    {
        JsonObject properties = Schema.Value["properties"]!.AsObject();
        string[] names = [.. properties.Select(p => p.Key).Where(k => k is not ("$schema" or "revision"))];
        string? name = Blank(section);
        if (name is null)
        {
            return new HelpOut(Overview, names, null);
        }
        if (!names.Contains(name, StringComparer.Ordinal))
        {
            throw new ModelContextProtocol.McpException($"There is no section '{name}'. Sections: {string.Join(", ", names)}.");
        }

        // References in the schema are paths from its root ("#/properties/parse/..."), so the answer keeps that shape:
        // the section asked for, and the sections it refers to.
        var kept = new JsonObject();
        var open = new Queue<string>([name]);
        while (open.TryDequeue(out string? next))
        {
            if (kept.ContainsKey(next))
            {
                continue;
            }
            JsonNode part = properties[next]!.DeepClone();
            kept[next] = part;
            foreach (string target in References(part))
            {
                open.Enqueue(target);
            }
        }
        return new HelpOut(name == "rules" ? Rules : Overview, names, new JsonObject { ["properties"] = kept });
    }

    /// <summary>The top-level sections a part of the schema refers to.</summary>
    private static IEnumerable<string> References(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => p.Key == "$ref" && p.Value is JsonValue v && v.TryGetValue(out string? path)
            ? [path.Split('/')[2]]
            : References(p.Value)),
        JsonArray a => a.SelectMany(References),
        _ => [],
    };
}
