// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.FbmpMcp.Tools;
using ModelContextProtocol;

namespace Fbmcp.FbmpMcp.Tests;

public sealed class RuleToolTests : IDisposable
{
    private const string Parse = """
        { "parser": "pattern", "settings": { "pattern": "%{ts:iso8601} [%{level}] %{msg}" },
          "filter": { "attribute": "level", "equals": "ERROR" } }
        """;

    private const string Payment = """
        { "name": "payment", "kind": "sequence", "by": ["terminal", "attrs.txn"], "within": "5m",
          "steps": [
            { "name": "start", "filter": { "contains": "PAYMENT START" } },
            { "name": "error", "filter": { "attribute": "level", "equals": "ERROR" }, "mode": "forbidden" },
            { "name": "end", "filter": { "contains": "PAYMENT END" } }
          ],
          "capture": [ { "step": "start", "attr": "amount" } ] }
        """;

    private const string Log = """
        2026-12-01T10:00:00Z [INFO] PAYMENT START txn=1
        2026-12-01T10:00:02Z [INFO] AUTH OK
        2026-12-01T10:00:03Z [ERROR] Printer jam
        2026-12-01T10:00:05Z [INFO] PAYMENT END txn=1
        2026-12-01T10:01:00Z [INFO] PAYMENT START txn=2

        """;

    private readonly TestServer _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Each_step_counts_its_lines_and_the_lines_come_in_order()
    {
        TryRuleOut r = _s.Rules.TryRule(Json.Of(Parse), Json.Of(Payment), text: Log);

        Assert.Equal("payment", r.Rule);
        Assert.Equal([2UL, 1UL, 1UL], r.Steps.Select(s => s.Hits));
        Assert.Equal("forbidden", r.Steps[1].Mode);
        Assert.Equal([1UL, 3UL, 4UL, 5UL], r.Lines.Select(l => l.Line));
        Assert.Equal(["error"], r.Lines[1].Steps);
        Assert.Equal("2026-12-01T10:00:00Z", r.Lines[0].Time);
        // The parse filter keeps only errors; rule steps see every line anyway, and the tool says so.
        Assert.Contains(r.Warnings, w => w.Contains("filter is not used", StringComparison.Ordinal));
    }

    [Fact]
    public void A_by_attribute_missing_from_step_lines_is_reported()
    {
        TryRuleOut r = _s.Rules.TryRule(Json.Of(Parse), Json.Of(Payment), text: Log);

        // The pattern has no txn attribute: every step line lacks it.
        Assert.Equal(2UL, r.Steps[0].MissingBy["txn"]);
        Assert.Contains(r.Warnings, w => w.Contains("no attribute 'txn'", StringComparison.Ordinal));
    }

    [Fact]
    public void A_step_that_matches_nothing_and_a_line_in_two_steps_are_warned_about()
    {
        const string rule = """
            { "name": "card-read", "kind": "duration",
              "steps": [ { "name": "inserted", "filter": { "contains": "PAYMENT" } },
                         { "name": "read", "filter": { "contains": "CARD READ" } },
                         { "name": "start", "filter": { "contains": "START" } } ] }
            """;
        TryRuleOut r = _s.Rules.TryRule(Json.Of(Parse), Json.Of(rule), text: Log);

        Assert.Contains(r.Warnings, w => w.Contains("Step 'read' matched no line", StringComparison.Ordinal));
        Assert.Contains(r.Warnings, w => w.Contains("2 line(s) matched more than one step", StringComparison.Ordinal));
        Assert.Contains(r.Warnings, w => w.Contains("two steps", StringComparison.Ordinal));
    }

    [Fact]
    public void A_file_works_like_text()
    {
        string path = _s.Write("atm.log", Log);
        TryRuleOut r = _s.Rules.TryRule(Json.Of(Parse), Json.Of(Payment), file: path);
        Assert.Equal("file", r.Source.Kind);
        Assert.Equal(2UL, r.Steps[0].Hits);
    }

    [Theory]
    [InlineData("""{ "name": "Pay", "steps": [ { "filter": { "contains": "x" } } ] }""")]
    [InlineData("""{ "name": "pay", "kind": "count", "steps": [ { "filter": { "contains": "x" } } ] }""")]
    [InlineData("""{ "name": "pay", "steps": [] }""")]
    [InlineData("""{ "name": "pay", "steps": [ { "filter": { "contains": "x", "prefix": "y" } } ] }""")]
    [InlineData("""{ "name": "pay", "steps": [ { "filter": { "contains": "x" }, "mode": "optional" } ] }""")]
    [InlineData("""{ "name": "pay", "colour": "red", "steps": [ { "filter": { "contains": "x" } } ] }""")]
    public void Wrong_rules_are_errors_the_model_can_fix(string rule) =>
        Assert.Throws<McpException>(() => _s.Rules.TryRule(Json.Of(Parse), Json.Of(rule), text: Log));
}
