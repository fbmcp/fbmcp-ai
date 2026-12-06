// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json.Nodes;

namespace Fbmcp.Admin.Api;

/// <summary>
/// fbmcp-assist's model settings (<c>/v1/settings</c>): AI mode's model, and whether AI mode is on. fbmcp-assist
/// allows them to fbmcp-c admins only. The API key is write-only: it never comes back, only its last characters.
/// </summary>
internal sealed class AssistClient(HttpClient http) : JsonApi(http, "fbmcp-assist")
{
    public const string HttpClientName = "fbmcp-assist";

    public Task<JsonNode?> SettingsAsync(CancellationToken ct) => SendAsync(HttpMethod.Get, "/v1/settings", null, ct);

    /// <summary>Saves a model; while AI mode is off, this switches it on.</summary>
    public Task<JsonNode?> SaveAsync(JsonObject change, CancellationToken ct) => SendAsync(HttpMethod.Put, "/v1/settings", change, ct);

    /// <summary>Switches AI mode off for everyone and wipes the saved address, model and API key.</summary>
    public Task<JsonNode?> SwitchOffAsync(CancellationToken ct) => SendAsync(HttpMethod.Delete, "/v1/settings", null, ct);

    public Task<JsonNode?> TestAsync(JsonObject change, CancellationToken ct) => SendAsync(HttpMethod.Post, "/v1/settings/test", change, ct);

    public Task<JsonNode?> ModelsAsync(JsonObject change, CancellationToken ct) => SendAsync(HttpMethod.Post, "/v1/settings/models", change, ct);

    protected override string Describe(HttpStatusCode status, string body) => status == HttpStatusCode.Forbidden
        ? "Only fbmcp-c admins can see or change AI mode (403)."
        : base.Describe(status, body);
}
