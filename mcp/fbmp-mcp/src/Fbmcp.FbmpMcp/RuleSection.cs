// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fbmcp.FbmpMcp;

/// <summary>
/// One entry of a workflow config's <c>rules.entries</c> (fbmcp-w docs/features/rules.md), with the same keys. The
/// server reads every key so a whole rule can be pasted in, but uses only the steps, <c>kind</c> and <c>by</c>.
/// </summary>
internal sealed record RuleSpec
{
    public string Name { get; set; } = "";
    public string? Kind { get; set; }
    public string? Description { get; set; }
    public IReadOnlyList<string>? By { get; set; }
    public string? Within { get; set; }
    public string? OnRestart { get; set; }
    public IReadOnlyList<RuleStepSpec> Steps { get; set; } = [];
    public JsonElement? Capture { get; set; }
    public bool? Rows { get; set; }
    public bool? KeepStepText { get; set; }
    public int? MaxHits { get; set; }

    /// <summary>The name of step <paramref name="i"/>: its own, or step1, step2, … like fbmcp-w.</summary>
    public string StepName(int i) => Steps[i].Name is { Length: > 0 } n ? n : "step" + (i + 1);
}

internal sealed record RuleStepSpec
{
    public string? Name { get; set; }
    public FilterNode Filter { get; set; } = new();

    /// <summary>required (default), expected or forbidden.</summary>
    public string? Mode { get; set; }
}

/// <summary>Reads a rule like the parse object: camelCase keys, comments and trailing commas allowed, unknown keys are errors.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(RuleSpec))]
internal sealed partial class RuleJsonContext : JsonSerializerContext;
