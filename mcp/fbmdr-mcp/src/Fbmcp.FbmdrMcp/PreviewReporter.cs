// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Text.Json;
using Fbmdr;

namespace Fbmcp.FbmdrMcp;

/// <summary>The rows and columns one preview collected.</summary>
internal sealed class PreviewCollector(int max)
{
    public int Max { get; } = max;
    public List<JsonElement> Rows { get; } = [];
    public IReadOnlyList<Field> Columns { get; set; } = [];
    public long Total { get; set; }
}

/// <summary>
/// A reporter that keeps the first rows in memory, encoded by fbmdr's own NDJSON encoder, so a preview shows the
/// typed values every real reporter gets. fbmdr creates it; its config carries the id of the collector to fill.
/// </summary>
internal sealed class PreviewReporter : Reporter
{
    public const string TypeName = "mcp_preview";

    private static readonly ConcurrentDictionary<string, PreviewCollector> Collectors = new(StringComparer.Ordinal);

    private PreviewCollector? _collector;

    /// <summary>Starts a collector; pass its id as the reporter's "id" option.</summary>
    public static string Begin(int max)
    {
        string id = Guid.NewGuid().ToString("N");
        Collectors[id] = new PreviewCollector(max);
        return id;
    }

    public static PreviewCollector End(string id) =>
        Collectors.TryRemove(id, out PreviewCollector? c) ? c : new PreviewCollector(0);

    public override void Open()
    {
        string id = Context.RequireString("id");
        _collector = Collectors.TryGetValue(id, out PreviewCollector? c)
            ? c
            : throw new ReporterException($"no preview collector '{id}'");
        _collector.Columns = Context.Fields;
    }

    public override void Write(BatchView batch)
    {
        PreviewCollector c = _collector!;
        c.Total += batch.RowCount;
        long need = Math.Min(c.Max - c.Rows.Count, batch.RowCount);
        if (need <= 0)
        {
            return;
        }
        byte[] ndjson = Context.Encode(batch, Fbmdr.Encoding.Ndjson, 0, need);
        foreach (string line in System.Text.Encoding.UTF8.GetString(ndjson).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using JsonDocument doc = JsonDocument.Parse(line);
            c.Rows.Add(doc.RootElement.Clone());
        }
    }
}
