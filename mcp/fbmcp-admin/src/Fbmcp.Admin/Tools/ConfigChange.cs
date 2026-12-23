// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Fbmcp.Admin.Tools;

/// <summary>What saving a config would change, in lines a person can read, and a code that stands for exactly that save.</summary>
internal static class ConfigChange
{
    private const int MaxLines = 25;
    private const int MaxValue = 160;

    /// <summary>One line per changed path, such as <c>/rules/entries/0/within: "5m" → "10m"</c>.</summary>
    public static IReadOnlyList<string> Describe(JsonNode? before, JsonNode after)
    {
        var lines = new List<string>();
        Compare("", before, after, lines);
        if (lines.Count > MaxLines)
        {
            int more = lines.Count - MaxLines;
            lines.RemoveRange(MaxLines, more);
            lines.Add($"... and {more} more changes");
        }
        return lines;
    }

    /// <summary>
    /// The same for the same workflow, revision and config, whatever the order of the keys; different for any other save.
    /// So a yes to one config cannot be used to save another.
    /// </summary>
    public static string Code(string workflowId, string? eTag, JsonNode config)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{workflowId}\n{eTag}\n{Sorted(config)?.ToJsonString()}"));
        return Convert.ToHexStringLower(hash)[..16];
    }

    private static void Compare(string path, JsonNode? before, JsonNode? after, List<string> lines)
    {
        if (JsonNode.DeepEquals(before, after))
        {
            return;
        }
        if (before is JsonObject b && after is JsonObject a)
        {
            foreach (string key in b.Select(p => p.Key).Union(a.Select(p => p.Key)))
            {
                Member($"{path}/{key}", b.ContainsKey(key), b[key], a.ContainsKey(key), a[key], lines);
            }
        }
        else if (before is JsonArray x && after is JsonArray y)
        {
            for (int i = 0; i < Math.Max(x.Count, y.Count); i++)
            {
                Member($"{path}/{i}", i < x.Count, i < x.Count ? x[i] : null, i < y.Count, i < y.Count ? y[i] : null, lines);
            }
        }
        else
        {
            lines.Add($"{path}: {Short(before)} → {Short(after)}");
        }
    }

    private static void Member(string path, bool had, JsonNode? before, bool has, JsonNode? after, List<string> lines)
    {
        if (!had)
        {
            lines.Add($"{path}: added {Short(after)}");
        }
        else if (!has)
        {
            lines.Add($"{path}: removed {Short(before)}");
        }
        else
        {
            Compare(path, before, after, lines);
        }
    }

    private static string Short(JsonNode? value)
    {
        string text = value?.ToJsonString() ?? "null";
        return text.Length <= MaxValue ? text : text[..MaxValue] + "...";
    }

    private static JsonNode? Sorted(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, Sorted(p.Value)))),
        JsonArray a => new JsonArray([.. a.Select(Sorted)]),
        _ => node?.DeepClone(),
    };
}
