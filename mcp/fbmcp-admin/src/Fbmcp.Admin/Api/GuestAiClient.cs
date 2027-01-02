// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json.Nodes;

namespace Fbmcp.Admin.Api;

/// <summary>
/// The models that read what guests write, at the service that keeps those texts (<c>/api/v1/ai/…</c>): whether they work,
/// and which ones they are. Only admins may see or change them. The API key never comes back, only its last characters.
/// </summary>
internal abstract class GuestAiClient(HttpClient http, string service, string what) : JsonApi(http, service)
{
    private readonly string _at = "/api/v1/ai/" + what;

    public async Task<JsonNode?> ReadAsync(CancellationToken ct)
    {
        JsonNode? choice = await SendAsync(HttpMethod.Get, _at, null, ct).ConfigureAwait(false);
        return new JsonObject { ["choice"] = choice, ["model"] = await SendAsync(HttpMethod.Get, _at + "/model", null, ct).ConfigureAwait(false) };
    }

    public Task<JsonNode?> SwitchAsync(string[]? hosts, CancellationToken ct) =>
        SendAsync(HttpMethod.Put, _at, hosts is null ? new JsonObject { ["mode"] = "off" } : new JsonObject { ["mode"] = "on", ["hosts"] = new JsonArray([.. hosts.Select(h => (JsonNode)h)]) }, ct);

    public Task<JsonNode?> SaveAsync(JsonObject change, CancellationToken ct) => SendAsync(HttpMethod.Put, _at + "/model", change, ct);

    public Task<JsonNode?> RemoveAsync(CancellationToken ct) => SendAsync(HttpMethod.Delete, _at + "/model", null, ct);

    public Task<JsonNode?> TestAsync(JsonObject change, CancellationToken ct) => SendAsync(HttpMethod.Post, _at + "/model/test", change, ct);

    public Task<JsonNode?> ModelsAsync(JsonObject change, CancellationToken ct) => SendAsync(HttpMethod.Post, _at + "/model/list", change, ct);

    protected override string Describe(HttpStatusCode status, string body) => status == HttpStatusCode.Forbidden
        ? "Only admins can see or change the models that read what guests write (403)."
        : base.Describe(status, body);
}

/// <summary>Those that sort reviews and suggest replies.</summary>
internal sealed class ReviewAiClient(HttpClient http) : GuestAiClient(http, "fbmcp-crud-real-estate", "reviews");

/// <summary>The one that suggests answers to messages.</summary>
internal sealed class MessageAiClient(HttpClient http) : GuestAiClient(http, "fbmcp-messages", "messages");
