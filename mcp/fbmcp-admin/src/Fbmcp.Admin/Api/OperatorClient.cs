// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json.Nodes;

namespace Fbmcp.Admin.Api;

/// <summary>
/// The part of fbmcp-c's operator API (<c>/api/v1</c>) that configures the portal: workflows (with their rules), agents
/// and their credentials, and licenses. fbmcp-c checks the caller's roles: viewer reads, operator saves workflows,
/// admin changes agents, credentials and licenses.
/// </summary>
internal sealed class OperatorClient(HttpClient http) : JsonApi(http, "fbmcp-c")
{
    public const string HttpClientName = "fbmcp-c";

    // fbmcp-c clamps pageSize to 1-500.
    private const int MaxPageSize = 500;

    public async Task<JsonArray> ListWorkflowsAsync(CancellationToken ct)
    {
        var all = new JsonArray();
        for (int page = 1; ; page++)
        {
            JsonNode p = await SendAsync(HttpMethod.Get, $"/api/v1/workflows?page={page}&pageSize={MaxPageSize}", null, ct).ConfigureAwait(false)
                ?? new JsonObject();
            JsonArray items = p["items"]?.AsArray() ?? [];
            foreach (JsonNode? item in items)
            {
                all.Add(item?.DeepClone());
            }
            // Numbers may come as strings, as fbmcp-c's OpenAPI document allows.
            int total = int.TryParse(p["total"]?.ToString(), out int t) ? t : all.Count;
            if (items.Count == 0 || all.Count >= total)
            {
                return all;
            }
        }
    }

    public Task<JsonNode?> GetWorkflowAsync(string workflowId, CancellationToken ct) =>
        SendAsync(HttpMethod.Get, $"/api/v1/workflows/{Path(workflowId)}", null, ct);

    public Task<JsonNode?> RevisionsAsync(string workflowId, CancellationToken ct) =>
        SendAsync(HttpMethod.Get, $"/api/v1/workflows/{Path(workflowId)}/revisions", null, ct);

    public Task<JsonNode?> DiffAsync(string workflowId, long from, long to, CancellationToken ct) =>
        SendAsync(HttpMethod.Get, $"/api/v1/workflows/{Path(workflowId)}/diff?from={from}&to={to}", null, ct);

    /// <summary>
    /// Saves a workflow's config as a new revision. With <paramref name="eTag"/>, only on top of that revision (412
    /// otherwise); without, only when the workflow does not exist yet.
    /// </summary>
    public Task<JsonNode?> StoreConfigAsync(string workflowId, JsonObject config, string? eTag, CancellationToken ct) =>
        SendAsync(HttpMethod.Put, $"/api/v1/workflows/{Path(workflowId)}/config", new JsonObject { ["config"] = config }, ct,
            h =>
            {
                if (eTag is null)
                {
                    h.TryAddWithoutValidation("If-None-Match", "*");
                }
                else
                {
                    h.TryAddWithoutValidation("If-Match", eTag);
                }
            });

    public Task<JsonNode?> RulesAsync(string? workflow, CancellationToken ct) =>
        SendAsync(HttpMethod.Get, workflow is null ? "/api/v1/rules" : $"/api/v1/rules?workflow={Path(workflow)}", null, ct);

    public Task<JsonNode?> AgentsAsync(CancellationToken ct) => SendAsync(HttpMethod.Get, "/api/v1/agents", null, ct);

    public Task<JsonNode?> CreateAgentAsync(string id, string? displayName, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, "/api/v1/agents", new JsonObject { ["id"] = id, ["displayName"] = displayName }, ct);

    public Task<JsonNode?> SetAgentEnabledAsync(string agentId, bool enabled, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, $"/api/v1/agents/{Path(agentId)}/{(enabled ? "enable" : "disable")}", null, ct);

    public Task<JsonNode?> CredentialsAsync(string agentId, CancellationToken ct) =>
        SendAsync(HttpMethod.Get, $"/api/v1/agents/{Path(agentId)}/credentials", null, ct);

    public Task<JsonNode?> CreateCredentialAsync(string agentId, string name, DateTimeOffset? expiresAt, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, $"/api/v1/agents/{Path(agentId)}/credentials",
            new JsonObject { ["name"] = name, ["expiresAt"] = expiresAt?.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture) }, ct);

    public Task<JsonNode?> RevokeCredentialAsync(string credentialId, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, $"/api/v1/credentials/{Path(credentialId)}/revoke", null, ct);

    public Task<JsonNode?> LicensesAsync(CancellationToken ct) => SendAsync(HttpMethod.Get, "/api/v1/licenses", null, ct);

    public Task<JsonNode?> PutLicenseAsync(string product, string token, CancellationToken ct) =>
        SendAsync(HttpMethod.Put, $"/api/v1/licenses/{Path(product)}", new JsonObject { ["token"] = token }, ct);

    public Task<JsonNode?> MeAsync(CancellationToken ct) => SendAsync(HttpMethod.Get, "/api/v1/me", null, ct);
}
