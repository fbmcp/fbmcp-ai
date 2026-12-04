// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fbmcp.Assist.Chat;

/// <summary>
/// One answer, sent to daph as Server-Sent Events (docs/api.md): <c>step</c> (what the assistant is doing),
/// <c>text</c> (a piece of the answer), <c>tile</c> (a checked tile spec), <c>error</c> and <c>done</c>.
/// Tools and the model loop write here at the same time, so each event is written whole.
/// </summary>
internal sealed class AssistTurn(HttpResponse response, string subjectToken) : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>daph's token for this service. Exchanged per audience; never sent on.</summary>
    public string SubjectToken { get; } = subjectToken;

    /// <summary>The tiles shown in this answer.</summary>
    public int Tiles { get; private set; }

    public Task StepAsync(string text, CancellationToken ct) => SendAsync("step", new { text }, ct);

    public Task TextAsync(string delta, CancellationToken ct) => SendAsync("text", new { delta }, ct);

    public Task TileAsync(string id, int width, JsonObject spec, CancellationToken ct)
    {
        Tiles++;
        return SendAsync("tile", new { id, width, spec }, ct);
    }

    public Task ErrorAsync(string message, CancellationToken ct) => SendAsync("error", new { message }, ct);

    public Task DoneAsync(CancellationToken ct) => SendAsync("done", new { tiles = Tiles }, ct);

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
