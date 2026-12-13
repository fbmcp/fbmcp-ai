// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;
using Fbmcp.Assist.Chat;
using Microsoft.Extensions.AI;

namespace Fbmcp.Assist.Tools;

/// <summary>
/// The model's <c>propose_outline</c> tool (mode "outline"): a report's title and sections. daph shows the outline for
/// the user to change, then asks for each section on its own (mode "section"), so even a small model writes one short
/// piece at a time.
/// </summary>
internal sealed class ProposeOutlineFunction(AssistTurn turn) : AIFunction
{
    public const string ToolName = "propose_outline";
    public const int MaxSections = 7;

    private static readonly JsonElement Schema = JsonDocument.Parse("""
        {
          "type": "object",
          "properties": {
            "title": { "type": "string", "description": "The report's title, at most 10 words, without dates." },
            "sections": {
              "type": "array", "minItems": 1, "maxItems": 7,
              "items": {
                "type": "object",
                "properties": {
                  "heading": { "type": "string", "description": "At most 8 words." },
                  "ask": { "type": "string", "description": "The question this section answers, with the workflow ids it needs." }
                },
                "required": ["heading", "ask"]
              }
            }
          },
          "required": ["title", "sections"]
        }
        """).RootElement.Clone();

    public override string Name => ToolName;

    public override string Description =>
        "Proposes the outline of a report: a title and 3-7 sections, each with a heading and the question it answers. " +
        "The user changes it, then each section is written on its own. Call it once.";

    public override JsonElement JsonSchema => Schema;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        string title = Line(Text(arguments, "title"), 120);
        var sections = new List<OutlineSection>();
        if (arguments.TryGetValue("sections", out object? raw) && Json(raw) is { ValueKind: JsonValueKind.Array } list)
        {
            foreach (JsonElement item in list.EnumerateArray().Take(MaxSections))
            {
                string heading = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("heading", out JsonElement h) ? Line(h.ToString(), 120) : "";
                string ask = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("ask", out JsonElement a) ? Line(a.ToString(), 400) : "";
                if (heading.Length > 0) sections.Add(new OutlineSection(heading, ask));
            }
        }
        if (title.Length == 0 || sections.Count == 0)
        {
            return $"Not shown. Give a title and 1-{MaxSections} sections, each with a heading and ask, and call {ToolName} again.";
        }
        await turn.OutlineAsync(title, sections, cancellationToken).ConfigureAwait(false);
        return "Shown. Reply with one short line: the outline is ready.";
    }

    internal static string Text(AIFunctionArguments arguments, string key) =>
        arguments.TryGetValue(key, out object? v) ? Json(v) is { ValueKind: JsonValueKind.String } e ? e.GetString() ?? "" : v?.ToString() ?? "" : "";

    internal static JsonElement? Json(object? value) => value switch
    {
        null => null,
        JsonElement e => e,
        string s => JsonSerializer.SerializeToElement(s),
        _ => JsonSerializer.SerializeToElement(value),
    };

    /// <summary>One line of at most <paramref name="max"/> characters.</summary>
    internal static string Line(string? text, int max)
    {
        string line = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= max ? line : line[..max];
    }
}

/// <summary>
/// The model's <c>write_section</c> tool (mode "section"): the section's text and the tiles to place in it. daph turns
/// it into report blocks, with the data reads of this answer as the text's sources. A section carries its data: the
/// first call without any tile shown is sent back once, asking for a chart; a second call is written as it is.
/// </summary>
internal sealed class WriteSectionFunction(AssistTurn turn) : AIFunction
{
    public const string ToolName = "write_section";
    public const int MaxText = 4000;

    private bool askedForChart;

    private static readonly JsonElement Schema = JsonDocument.Parse("""
        {
          "type": "object",
          "properties": {
            "text": { "type": "string", "description": "2-5 short sentences, the finding first in bold. Only numbers from tool results." },
            "tiles": { "type": "array", "items": { "type": "string" }, "description": "The ids of tiles you showed with propose_tile, to place in this section." }
          },
          "required": ["text"]
        }
        """).RootElement.Clone();

    public override string Name => ToolName;

    public override string Description =>
        "Writes the report section: its text and the ids of the tiles (from propose_tile) to place in it. Call it once, " +
        "after reading the numbers.";

    public override JsonElement JsonSchema => Schema;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        string text = ProposeOutlineFunction.Text(arguments, "text").ReplaceLineEndings("\n").Trim();
        if (text.Length == 0)
        {
            return $"Not written. Give the text and call {ToolName} again.";
        }
        if (turn.Tiles == 0 && !askedForChart)
        {
            askedForChart = true;
            return $"Not written yet: the section has no chart. Show 1-2 tiles with propose_tile that chart the numbers in the text, then call {ToolName} again with their ids.";
        }
        if (text.Length > MaxText) text = text[..MaxText];
        var tiles = new List<string>();
        if (arguments.TryGetValue("tiles", out object? raw) && ProposeOutlineFunction.Json(raw) is { ValueKind: JsonValueKind.Array } list)
        {
            // Only tiles of this answer: a made-up id would place nothing.
            tiles.AddRange(list.EnumerateArray().Select(t => t.ToString()).Where(turn.HasTile).Distinct(StringComparer.Ordinal));
        }
        await turn.SectionAsync(text, tiles, cancellationToken).ConfigureAwait(false);
        return "Written. Reply with the single word Done.";
    }
}
