// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fbmp;
using ModelContextProtocol.Server;
using static Fbmcp.FbmpMcp.Tools.ToolSupport;

namespace Fbmcp.FbmpMcp.Tools;

internal sealed record StepHitsOut(
    string Name, string Mode, ulong Hits, ulong WithoutTime, IReadOnlyDictionary<string, ulong> MissingBy,
    IReadOnlyList<RecordOut> Samples);

internal sealed record RuleLineOut(ulong Line, string? Time, IReadOnlyList<string> Steps, string Raw);

internal sealed record TryRuleOut(
    string Rule, string Kind, string Parser, SourceOut Source, ulong Seen, IReadOnlyList<StepHitsOut> Steps,
    int Shown, IReadOnlyList<RuleLineOut> Lines, IReadOnlyList<string> Warnings, string Note);

/// <summary>Tests a business rule's step filters (fbmcp-w docs/features/rules.md) on sample lines or a log file.</summary>
[McpServerToolType]
internal sealed partial class RuleTools(FbmpEngine engine, PathGuard guard)
{
    private const int MaxSampleBytes = 16 * 1024 * 1024;
    private const int SamplesPerStep = 3;
    private const int MaxSteps = 32;

    [McpServerTool(Name = "try_rule", Title = "Test a rule's steps on log lines", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Tests the step filters of a business rule (a workflow config's rules.entries item: a duration from a start line " +
        "to an end line, or a sequence of lines for one transaction) on sample lines or the start of a log file. Shows how " +
        "many lines each step matches, a few of them, the lines in order with the steps they matched, and warnings: a " +
        "step that matches nothing, a line that matches two steps, a 'by' attribute missing from step lines. Use it to " +
        "write or fix a rule before saving it in the workflow.")]
    public TryRuleOut TryRule(
        [Description("The workflow's parse section: {\"parser\":..., \"settings\":{...}}. Its filter is not used: rules see every line.")]
        JsonElement parse,
        [Description("The rule: {\"name\":\"payment\", \"kind\":\"sequence\" or \"duration\", \"by\":[\"terminal\",\"attrs.txn\"], " +
                     "\"within\":\"5m\", \"steps\":[{\"name\":\"start\", \"filter\":{...}, \"mode\":\"required|expected|forbidden\"}]}.")]
        JsonElement rule,
        [Description("Log lines to test. Use this or 'file'.")] string? text = null,
        [Description("A log file to read the start of, relative to the first allowed folder or absolute. Use this or 'text'.")] string? file = null,
        [Description("How many bytes of 'file' to read, 1 to 16777216 (default 1048576). Cut at the last full line.")] int maxBytes = 1024 * 1024,
        [Description("How many matched lines to list in order, 1 to 200.")] int maxLines = 30) => Run(() =>
    {
        Clamp(maxBytes, 1, MaxSampleBytes, nameof(maxBytes));
        Clamp(maxLines, 1, 200, nameof(maxLines));
        if (string.IsNullOrEmpty(text) == string.IsNullOrEmpty(file))
        {
            throw new ArgumentException("Give exactly one of 'text' or 'file'.");
        }
        ParseSpec spec = engine.ReadSpec(parse);
        RuleSpec r = ReadRule(rule);
        string kind = r.Kind ?? "sequence";
        string[] names = [.. Enumerable.Range(0, r.Steps.Count).Select(r.StepName)];
        string[] modes = [.. r.Steps.Select(s => s.Mode ?? "required")];
        string[] byAttrs = [.. (r.By ?? ["terminal"]).Where(b => b.StartsWith("attrs.", StringComparison.Ordinal)).Select(b => b[6..])];

        byte[] bytes;
        SourceOut source;
        if (!string.IsNullOrEmpty(text))
        {
            bytes = Encoding.UTF8.GetBytes(text);
            source = new SourceOut("text", "text", bytes.Length, false);
        }
        else
        {
            string full = guard.File(file!);
            (bytes, bool cut) = ParseTools.ReadStart(full, maxBytes);
            source = new SourceOut("file", guard.Display(full), bytes.Length, cut);
        }

        using FbmpSession session = engine.TaggedSession(spec.Config, [.. r.Steps.Select(s => s.Filter)]);
        using FbmpResults results = session.ParseMemory(source.Name, bytes);
        ParseTools.CheckStatus(results.Status);
        ulong seen = results.Inputs.Count > 0 ? results.Inputs[0].Seen : 0;

        var hits = new ulong[names.Length];
        var withoutTime = new ulong[names.Length];
        var missing = names.Select(_ => byAttrs.ToDictionary(a => a, _ => 0UL, StringComparer.Ordinal)).ToArray();
        var samples = names.Select(_ => new List<RecordOut>()).ToArray();
        var lines = new List<RuleLineOut>();
        ulong multi = 0;
        foreach (FbmpRecord rec in results)
        {
            ulong mask = rec.TagMask >> 1;
            if (mask == 0)
            {
                continue;
            }
            var matched = new List<string>();
            RecordOut? shown = null;
            for (int k = 0; k < names.Length; k++)
            {
                if ((mask & (1UL << k)) == 0)
                {
                    continue;
                }
                matched.Add(names[k]);
                hits[k]++;
                if (!rec.HasTime) withoutTime[k]++;
                if (byAttrs.Length > 0 || samples[k].Count < SamplesPerStep)
                {
                    shown ??= FbmpEngine.ToOut(rec, null);
                    foreach (string a in byAttrs.Where(a => !shown.Attributes.ContainsKey(a)))
                    {
                        missing[k][a]++;
                    }
                    if (samples[k].Count < SamplesPerStep) samples[k].Add(shown);
                }
            }
            if (matched.Count > 1) multi++;
            if (lines.Count < maxLines)
            {
                lines.Add(new RuleLineOut(rec.LineNumber, rec.HasTime ? FbmpEngine.Iso(rec.TimestampNs) : null, matched,
                    FbmpEngine.Truncate(rec.RawString.TrimEnd('\r', '\n'), FbmpEngine.MaxRawChars)));
            }
        }

        var warnings = new List<string>(spec.Warnings);
        if (spec.Config.Filter is not null)
        {
            warnings.Add("The parse section's filter is not used here: rule steps see every line, next to the workflow's filter.");
        }
        if (kind == "duration" && names.Length != 2)
        {
            warnings.Add($"A duration rule has two steps, a start and an end; this one has {names.Length}.");
        }
        if (kind == "duration" && modes.Any(m => m != "required"))
        {
            warnings.Add("Duration rules have only required steps; expected and forbidden are for sequence rules.");
        }
        for (int k = 0; k < names.Length; k++)
        {
            if (hits[k] == 0)
            {
                warnings.Add(modes[k] == "forbidden"
                    ? $"Step '{names[k]}' (forbidden) matched no line here. That is fine if these lines have no such failure."
                    : $"Step '{names[k]}' matched no line. Check its filter against the lines (and the attribute names try_parser shows).");
            }
            else if (withoutTime[k] > 0)
            {
                warnings.Add($"{withoutTime[k]} line(s) of step '{names[k]}' have no time: the rule needs times to order steps and measure durations.");
            }
            foreach ((string a, ulong n) in missing[k].Where(m => m.Value > 0))
            {
                warnings.Add($"{n} of {hits[k]} line(s) of step '{names[k]}' have no attribute '{a}' (by: attrs.{a}), so they cannot be matched to a transaction.");
            }
        }
        if (multi > 0)
        {
            warnings.Add($"{multi} line(s) matched more than one step. Make the step filters tell the lines apart.");
        }
        if (source.Cut)
        {
            warnings.Add("The sample was cut to maxBytes; steps later in the file are not counted.");
        }

        StepHitsOut[] steps = [.. names.Select((n, k) => new StepHitsOut(n, modes[k], hits[k], withoutTime[k], missing[k], samples[k]))];
        return new TryRuleOut(r.Name, kind, spec.Config.Parser, source, seen, steps, lines.Count, lines, warnings,
            "This tests each step's filter, not whole instances: fbmcp-w then pairs the steps per 'by' key, in time order, " +
            "within 'within'. 'lines' lists the matched lines in file order with the steps each matched.");
    });

    private static RuleSpec ReadRule(JsonElement rule)
    {
        if (rule.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("'rule' must be a JSON object, one entry of the workflow config's rules.entries.");
        }
        RuleSpec r;
        try
        {
            r = rule.Deserialize(RuleJsonContext.Default.RuleSpec) ?? throw new ArgumentException("'rule' is empty.");
        }
        catch (JsonException e)
        {
            throw new ArgumentException($"'rule' is not a valid rule: {e.Message}", e);
        }
        if (!RuleName().IsMatch(r.Name))
        {
            throw new ArgumentException("'rule.name' is required: 1-64 lower case letters, digits, '_' or '-', starting with a letter.");
        }
        if (r.Kind is not (null or "sequence" or "duration"))
        {
            throw new ArgumentException("'rule.kind' must be sequence (the default) or duration.");
        }
        if (r.Steps.Count is 0 or > MaxSteps)
        {
            throw new ArgumentException($"'rule.steps' needs 1 to {MaxSteps} steps.");
        }
        for (int i = 0; i < r.Steps.Count; i++)
        {
            if (r.Steps[i].Mode is not (null or "required" or "expected" or "forbidden"))
            {
                throw new ArgumentException($"Step {i + 1}: mode must be required, expected or forbidden.");
            }
            if (r.Steps[i].Filter.Operators().Count != 1)
            {
                throw new ArgumentException($"Step {i + 1} ('{r.StepName(i)}'): its filter needs exactly one operator, such as contains or regex.");
            }
        }
        return r;
    }

    [GeneratedRegex("^[a-z][a-z0-9_-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex RuleName();
}
