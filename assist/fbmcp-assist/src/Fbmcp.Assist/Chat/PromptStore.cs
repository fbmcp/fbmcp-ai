// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Fbmcp.Auth;

namespace Fbmcp.Assist.Chat;

/// <summary>
/// The installation's notes for each vertical, which admins write in daph (Administration > AI prompts) and fbmcp-c keeps
/// (<c>GET /api/v1/assistant/prompts/{preset}</c>). Read as the asking user and kept for a minute, as they are the same
/// for everyone. When fbmcp-c cannot say (down, or a version without them), the answer goes on without notes.
/// </summary>
internal sealed partial class PromptStore(IHttpClientFactory http, IAuthTokenService tokens, TimeProvider clock, ILogger<PromptStore> log)
{
    public const string HttpClientName = "fbmcp-c-prompts";
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<string, (string Notes, DateTimeOffset At)> cache = new(StringComparer.Ordinal);

    public async Task<string> NotesAsync(string preset, string subjectToken, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (cache.TryGetValue(preset, out var hit) && now - hit.At < Keep)
        {
            return hit.Notes;
        }
        try
        {
            string token = await tokens.ForAudienceAsync(subjectToken, "fbmcp-c", ct).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/assistant/prompts/{Uri.EscapeDataString(preset)}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using HttpClient c = http.CreateClient(HttpClientName);
            using HttpResponseMessage response = await c.SendAsync(request, ct).ConfigureAwait(false);
            string notes = "";
            if (response.IsSuccessStatusCode)
            {
                notes = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false))?["instructions"]?.GetValue<string>() ?? "";
            }
            cache[preset] = (notes, now);
            return notes;
        }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException or InvalidOperationException or AuthServiceException
                                      or TaskCanceledException && !ct.IsCancellationRequested)
        {
            NotesUnreadable(log, preset, e);
            return cache.TryGetValue(preset, out var old) ? old.Notes : "";
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The notes for the {Preset} dashboards could not be read from fbmcp-c; answering without them")]
    private static partial void NotesUnreadable(ILogger logger, string preset, Exception error);
}
