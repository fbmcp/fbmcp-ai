// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fbmcp.Assist.Chat;

/// <summary>
/// One answer, sent to daph as Server-Sent Events: <c>step</c> (what the assistant is doing),
/// <c>text</c> (a piece of the answer), <c>tile</c> (a checked tile spec), <c>outline</c> and <c>section</c> (report
/// drafting), <c>error</c> and <c>done</c> (with the tokens used).
/// Tools and the model loop write here at the same time, so each event is written whole.
/// </summary>
/// <summary>One section of a proposed report outline.</summary>
internal sealed record OutlineSection(string Heading, string Ask);

internal sealed class AssistTurn(HttpResponse response, string subjectToken) : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>daph's token for this service. Exchanged per audience; never sent on.</summary>
    public string SubjectToken { get; } = subjectToken;

    private readonly List<string> reads = [];
    private readonly HashSet<string> tileIds = new(StringComparer.Ordinal);

    /// <summary>The tiles shown in this answer.</summary>
    public int Tiles { get; private set; }

    /// <summary>True once the model sent a report outline or section.</summary>
    public bool Drafted { get; private set; }

    /// <summary>What the data tools read in this answer, one line each: the sources of a report section's numbers.</summary>
    public IReadOnlyList<string> Reads
    {
        get { lock (reads) return [.. reads]; }
    }

    /// <summary>True when <paramref name="id"/> is a tile shown in this answer.</summary>
    public bool HasTile(string id)
    {
        lock (tileIds) return tileIds.Contains(id);
    }

    public Task StepAsync(string text, CancellationToken ct)
    {
        lock (reads) reads.Add(text);
        return SendAsync("step", new { text }, ct);
    }

    public Task TextAsync(string delta, CancellationToken ct) => SendAsync("text", new { delta }, ct);

    public Task TileAsync(string id, int width, JsonObject spec, CancellationToken ct)
    {
        Tiles++;
        lock (tileIds) tileIds.Add(id);
        return SendAsync("tile", new { id, width, spec }, ct);
    }

    /// <summary>A report outline: a title and sections, each with a heading and the question it answers.</summary>
    public Task OutlineAsync(string title, IReadOnlyList<OutlineSection> sections, CancellationToken ct)
    {
        Drafted = true;
        return SendAsync("outline", new { title, sections }, ct);
    }

    /// <summary>One written report section: its text, the tiles to place in it, and what was read for its numbers.</summary>
    public Task SectionAsync(string text, IReadOnlyList<string> tiles, CancellationToken ct)
    {
        Drafted = true;
        return SendAsync("section", new { text, tiles, sources = Reads }, ct);
    }

    public Task ErrorAsync(string message, CancellationToken ct) => SendAsync("error", new { message }, ct);

    public Task DoneAsync(CancellationToken ct) => DoneAsync(0, 0, null, ct);

    /// <summary>The end of the answer, with the tokens the model used for it (0 when the server did not say).</summary>
    /// <param name="notice">What the user should know about their day's limit; null: nothing.</param>
    public Task DoneAsync(long inputTokens, long outputTokens, string? notice, CancellationToken ct) =>
        SendAsync("done", new { tiles = Tiles, usage = new { inputTokens, outputTokens }, notice }, ct);

    private async Task SendAsync(string name, object data, CancellationToken ct)
    {
        string frame = $"event: {name}\ndata: {JsonSerializer.Serialize(data, Json)}\n\n";
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await response.Body.WriteAsync(Encoding.UTF8.GetBytes(frame), ct).ConfigureAwait(false);
            await response.Body.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose() => _lock.Dispose();
}
