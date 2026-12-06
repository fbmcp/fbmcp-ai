// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fbmcp.Admin.Api;
using ModelContextProtocol.Server;
using static Fbmcp.Admin.Tools.ToolSupport;

namespace Fbmcp.Admin.Tools;

/// <summary>A saved revision, without its config: what save_workflow_config needs and what changed.</summary>
internal sealed record SavedOut(string WorkflowId, JsonNode? Revision, string? ETag, IReadOnlyList<string> Warnings, string Note);

/// <summary>Workflow configs (the extract, parse, report and rules sections), with revisions and diffs.</summary>
[McpServerToolType]
internal sealed class WorkflowTools(OperatorClient api)
{
    [McpServerTool(Name = "list_workflows", Title = "List workflows", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists the workflows: id, latest revision number, description and when it last changed.")]
    public Task<JsonArray> ListWorkflows(CancellationToken ct = default) => Run(() => api.ListWorkflowsAsync(ct));

    [McpServerTool(Name = "get_workflow", Title = "Get a workflow's config", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Returns a workflow's latest revision: its config (a JSON object with the extract, parse, report and rules " +
        "sections), the revision number, and the eTag that save_workflow_config needs to save on top of it.")]
    public Task<JsonNode?> GetWorkflow(
        [Description("Workflow id from list_workflows.")] string workflowId,
        CancellationToken ct = default) => Run(() =>
            api.GetWorkflowAsync(Required(workflowId, "workflowId", "Call list_workflows to find one."), ct));

    [McpServerTool(Name = "list_revisions", Title = "List a workflow's revisions", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists every revision of a workflow, newest first, with who saved it, from where and when. Configs are left out; use diff_revisions to see changes.")]
    public Task<JsonArray> ListRevisions(
        [Description("Workflow id from list_workflows.")] string workflowId,
        CancellationToken ct = default) => Run(async () =>
    {
        JsonNode? all = await api.RevisionsAsync(Required(workflowId, "workflowId", "Call list_workflows to find one."), ct).ConfigureAwait(false);
        var list = new JsonArray();
        foreach (JsonNode? r in all?.AsArray() ?? [])
        {
            if (r is JsonObject o)
            {
                JsonObject copy = o.DeepClone().AsObject();
                copy.Remove("config");
                list.Add(copy);
            }
        }
        return list;
    });

    [McpServerTool(Name = "diff_revisions", Title = "Compare two revisions", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The changes between two revisions of a workflow, as a list of JSON paths with the old and the new value.")]
    public Task<JsonNode?> DiffRevisions(
        [Description("Workflow id from list_workflows.")] string workflowId,
        [Description("The older revision number.")] long from,
        [Description("The newer revision number.")] long to,
        CancellationToken ct = default) => Run(() =>
            api.DiffAsync(Required(workflowId, "workflowId", "Call list_workflows to find one."), from, to, ct));

    [McpServerTool(Name = "list_rules", Title = "List business rules", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists the business rules (durations, sequences) of one workflow or of all. Rules are part of the workflow " +
        "config (its rules section): change them with get_workflow and save_workflow_config.")]
    public Task<JsonNode?> ListRules(
        [Description("Only this workflow's rules. Empty: all workflows.")] string? workflow = null,
        CancellationToken ct = default) => Run(() => api.RulesAsync(Blank(workflow), ct));

    [McpServerTool(Name = "save_workflow_config", Title = "Save a workflow's config", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description(
        "Saves a workflow's whole config as a new revision; agents pick it up at their next config sync. To change an " +
        "existing workflow (its rules too), call get_workflow, change the config, and pass the eTag it returned: the " +
        "save only lands on top of that revision. Without eTag, it creates a new workflow and fails if one exists. " +
        "Needs fbmcp-c's operator role. Show the user the change (or diff_revisions afterwards) before saving.")]
    public Task<SavedOut> SaveWorkflowConfig(
        [Description("Workflow id. For a new workflow: letters, digits and dashes.")] string workflowId,
        [Description("The whole config, a JSON object (not only the changed part).")] JsonElement config,
        [Description("The eTag from get_workflow. Empty only to create a new workflow.")] string? eTag = null,
        CancellationToken ct = default) => Run(async () =>
    {
        string id = Required(workflowId, "workflowId", "Call list_workflows to find one.");
        if (config.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("'config' must be a JSON object: the whole workflow config.");
        }
        JsonObject body = JsonNode.Parse(config.GetRawText())!.AsObject();
        string? tag = Blank(eTag);
        JsonNode? saved = await api.StoreConfigAsync(id, body, tag, ct).ConfigureAwait(false);
        return new SavedOut(id, saved?["revision"]?.DeepClone(), saved?["eTag"]?.ToString(),
            [.. (saved?["warnings"]?.AsArray() ?? []).Select(w => w?.ToString() ?? "")],
            tag is null ? "Created. Agents that run it pick it up at their next config sync." : "Saved as a new revision. Agents pick it up at their next config sync.");
    });
}
