// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text.Json.Nodes;
using Fbmcp.Admin.Api;
using ModelContextProtocol.Server;
using static Fbmcp.Admin.Tools.ToolSupport;

namespace Fbmcp.Admin.Tools;

internal sealed record DoneOut(string Message);

/// <summary>Agents (the fbmcp-w machines) and the credentials they sign in with. Changes need fbmcp-c's admin role.</summary>
[McpServerToolType]
internal sealed class AgentTools(OperatorClient api)
{
    private const string FindAgent = "Call list_agents to find one.";

    [McpServerTool(Name = "list_agents", Title = "List agents", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists the fbmcp-w agents: online, disabled, version, host and which workflows each runs.")]
    public Task<JsonNode?> ListAgents(CancellationToken ct = default) => Run(() => api.AgentsAsync(ct));

    [McpServerTool(Name = "get_agent", Title = "Get one agent", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns one agent: online, disabled, version, host, last contact and the workflows it runs.")]
    public Task<JsonNode?> GetAgent(
        [Description("Agent id from list_agents.")] string agentId,
        CancellationToken ct = default) => Run(() => api.AgentAsync(Required(agentId, "agentId", FindAgent), ct));

    [McpServerTool(Name = "register_agent", Title = "Register an agent", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Registers a new agent id, so it can be given a credential (issue_credential) and work. Needs the admin role.")]
    public Task<JsonNode?> RegisterAgent(
        [Description("The new agent's id, for example docker-agent-02.")] string agentId,
        [Description("A name people recognise. Optional.")] string? displayName = null,
        CancellationToken ct = default) => Run(() =>
            api.CreateAgentAsync(Required(agentId, "agentId", "Name the new agent."), Blank(displayName), ct));

    [McpServerTool(Name = "disable_agent", Title = "Disable an agent", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Disables an agent: it gets no more work and its calls are refused until enabled again. Confirm with the user " +
        "first. Needs the admin role.")]
    public Task<DoneOut> DisableAgent(
        [Description("Agent id from list_agents.")] string agentId,
        CancellationToken ct = default) => Run(async () =>
    {
        string id = Required(agentId, "agentId", FindAgent);
        await api.SetAgentEnabledAsync(id, enabled: false, ct).ConfigureAwait(false);
        return new DoneOut($"{id} is disabled. enable_agent undoes it.");
    });

    [McpServerTool(Name = "enable_agent", Title = "Enable an agent", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Enables a disabled agent again. Needs the admin role.")]
    public Task<DoneOut> EnableAgent(
        [Description("Agent id from list_agents.")] string agentId,
        CancellationToken ct = default) => Run(async () =>
    {
        string id = Required(agentId, "agentId", FindAgent);
        await api.SetAgentEnabledAsync(id, enabled: true, ct).ConfigureAwait(false);
        return new DoneOut($"{id} is enabled.");
    });

    [McpServerTool(Name = "set_agent_workflows", Title = "Set an agent's workflow list", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description(
        "Replaces the list of workflow ids assigned to an existing agent. Every id must already exist (list_workflows). " +
        "The agent picks up added and removed workflows on its next config sync without restarting. Needs fbmcp-c's operator role.")]
    public Task<JsonNode?> SetAgentWorkflows(
        [Description("Agent id from list_agents.")] string agentId,
        [Description("Full list of workflow ids the agent should run (replaces its current list).")] IReadOnlyList<string> workflows,
        CancellationToken ct = default) => Run(() =>
    {
        string id = Required(agentId, "agentId", FindAgent);
        if (workflows is null)
        {
            throw new ArgumentException("'workflows' is required: pass the full list of workflow ids for the agent.");
        }
        return api.SetAgentWorkflowsAsync(id, workflows, ct);
    });

    [McpServerTool(Name = "list_credentials", Title = "List an agent's credentials", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists an agent's credentials: name, token prefix, expiry, revoked or not, last use. Tokens themselves never come back. Needs the admin role.")]
    public Task<JsonNode?> ListCredentials(
        [Description("Agent id from list_agents.")] string agentId,
        CancellationToken ct = default) => Run(() => api.CredentialsAsync(Required(agentId, "agentId", FindAgent), ct));

    [McpServerTool(Name = "issue_credential", Title = "Issue an agent credential", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description(
        "Issues a new credential for an agent. The answer holds the token once; it cannot be read again. Give it to the " +
        "user to put in the agent's configuration, and do not repeat it elsewhere. Needs the admin role.")]
    public Task<JsonNode?> IssueCredential(
        [Description("Agent id from list_agents.")] string agentId,
        [Description("A name for the credential, for example the machine it is for.")] string name,
        [Description("When it expires (ISO 8601). Empty: never.")] DateTimeOffset? expiresAt = null,
        CancellationToken ct = default) => Run(() =>
            api.CreateCredentialAsync(Required(agentId, "agentId", FindAgent), Required(name, "name", "Name the credential."), expiresAt, ct));

    [McpServerTool(Name = "revoke_credential", Title = "Revoke an agent credential", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Revokes a credential: the agent using it can no longer sign in. It cannot be undone. Confirm with the user first. Needs the admin role.")]
    public Task<DoneOut> RevokeCredential(
        [Description("Credential id from list_credentials.")] string credentialId,
        CancellationToken ct = default) => Run(async () =>
    {
        string id = Required(credentialId, "credentialId", "Call list_credentials to find one.");
        await api.RevokeCredentialAsync(id, ct).ConfigureAwait(false);
        return new DoneOut($"Credential {id} is revoked.");
    });
}
