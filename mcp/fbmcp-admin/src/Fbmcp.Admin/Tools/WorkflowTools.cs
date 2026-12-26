// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fbmcp.Admin.Api;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using static Fbmcp.Admin.Tools.ToolSupport;

namespace Fbmcp.Admin.Tools;

/// <summary>
/// What save_workflow_config did. Saved: the new revision and its eTag, without the config. Not saved yet: the changes
/// to show the user, and the confirmation code that saves exactly them.
/// </summary>
internal sealed record SavedOut(
    string WorkflowId, bool Saved, JsonNode? Revision, string? ETag, IReadOnlyList<string> Warnings, string Note,
    IReadOnlyList<string>? Changes = null, string? Confirmation = null);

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

    [McpServerTool(Name = "get_revision", Title = "Get one revision of a workflow", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns one saved revision of a workflow with its whole config, for example to restore it or to compare it by hand.")]
    public Task<JsonNode?> GetRevision(
        [Description("Workflow id from list_workflows.")] string workflowId,
        [Description("The revision number, from list_revisions.")] long revision,
        CancellationToken ct = default) => Run(() =>
            api.RevisionAsync(Required(workflowId, "workflowId", "Call list_workflows to find one."), revision, ct));

    [McpServerTool(Name = "diff_revisions", Title = "Compare two revisions", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The changes between two revisions of a workflow, as a list of JSON paths with the old and the new value.")]
    public Task<JsonNode?> DiffRevisions(
        [Description("Workflow id from list_workflows.")] string workflowId,
        [Description("The older revision number.")] long from,
        [Description("The newer revision number.")] long to,
        CancellationToken ct = default) => Run(() =>
            api.DiffAsync(Required(workflowId, "workflowId", "Call list_workflows to find one."), from, to, ct));

    [McpServerTool(Name = "list_rules", Title = "List rules", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists the rules of one workflow or of all, each with the question it answers on the dashboard. Rules are part of " +
        "the workflow config: rules.entries holds the ones about events (duration, sequence), rules.conditions the ones " +
        "about a value outside its limits. Change them with get_workflow and save_workflow_config.")]
    public Task<JsonNode?> ListRules(
        [Description("Only this workflow's rules. Empty: all workflows.")] string? workflow = null,
        CancellationToken ct = default) => Run(() => api.RulesAsync(Blank(workflow), ct));

    [McpServerTool(Name = "preview_rule", Title = "Try a condition rule on stored data", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Tries one condition rule (an item of rules.conditions) on the data already stored and returns what it would " +
        "find: cases, groups, impact. Nothing is saved. Use it before save_workflow_config, and tell the user how many " +
        "cases it finds. A rule about events (rules.entries) is tried with test_workflow_config instead. Needs fbmcp-c's operator role.")]
    public Task<JsonNode?> PreviewRule(
        [Description("Workflow id from list_workflows.")] string workflowId,
        [Description(
            "The rule, a JSON object: name, field (a measure of the dataset; empty counts records), agg, by (a dimension), " +
            "bucket (hour, day, month), start {op: below|above, value, compareTo: fixed|usual|lastYear}, end (the same, " +
            "optional), minBuckets, display {question, caseOne, caseMany, outcomes {completed {label, tone: good|bad|neutral}}, " +
            "impact {label, field}}. A share stored as 0.4 has the limit 0.4, not 40.")] JsonElement condition,
        CancellationToken ct = default) => Run(() => condition.ValueKind == JsonValueKind.Object
            ? api.PreviewRuleAsync(Required(workflowId, "workflowId", "Call list_workflows to find one."), JsonNode.Parse(condition.GetRawText())!.AsObject(), ct)
            : throw new ArgumentException("'condition' must be a JSON object: one item of rules.conditions."));

    [McpServerTool(Name = "save_workflow_config", Title = "Save a workflow's config", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description(
        "Saves a workflow's whole config as a new revision; agents pick it up at their next config sync. To change an " +
        "existing workflow (its rules too), call get_workflow, change the config, and pass the eTag it returned: the " +
        "save only lands on top of that revision. Without eTag, it creates a new workflow and fails if one exists. " +
        "The user must confirm. Where the client can ask them, this server does, and saves on their yes. Elsewhere the " +
        "first call saves nothing (saved false) and returns the changes and a confirmation code: show the user the " +
        "changes, wait for their yes, then call again with the same arguments and the code. Never use the code without " +
        "that yes. Needs fbmcp-c's operator role.")]
    public Task<SavedOut> SaveWorkflowConfig(
        [Description("Workflow id. For a new workflow: letters, digits and dashes.")] string workflowId,
        [Description("The whole config, a JSON object (not only the changed part). Passwords and tokens of a source are ${env:NAME}, never values: the config is stored and shown.")] JsonElement config,
        [Description("The eTag from get_workflow. Empty only to create a new workflow.")] string? eTag = null,
        [Description("The code from the first call, only after the user said yes to its changes. Empty at the first call.")] string? confirmation = null,
        RequestContext<CallToolRequestParams>? context = null,
        CancellationToken ct = default) => Run(async () =>
    {
        string id = Required(workflowId, "workflowId", "Call list_workflows to find one.");
        if (config.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("'config' must be a JSON object: the whole workflow config.");
        }
        JsonObject body = JsonNode.Parse(config.GetRawText())!.AsObject();
        string? tag = Blank(eTag);
        string code = ConfigChange.Code(id, tag, body);

        // A client that can ask its user is always asked through; the code alone is not enough there.
        bool canAsk = context is { Server: { IsMrtrSupported: true, ClientCapabilities.Elicitation: not null } };
        if (canAsk && context!.Params is { InputResponses: { } answers } p && p.RequestState == code
            && answers.TryGetValue(ConfirmKey, out InputResponse? answer))
        {
            if (answer.Deserialize(InputResponse.ElicitResultJsonTypeInfo) is not { IsAccepted: true })
            {
                return new SavedOut(id, false, null, tag, [], "The user did not agree. Nothing was saved. Ask them what to change.");
            }
        }
        else if (canAsk || Blank(confirmation) != code)
        {
            IReadOnlyList<string> changes = await ChangesAsync(id, tag, body, ct).ConfigureAwait(false);
            if (canAsk)
            {
                throw new InputRequiredException(
                    new Dictionary<string, InputRequest> { [ConfirmKey] = InputRequest.ForElicitation(Question(id, tag, changes)) }, code);
            }
            return new SavedOut(id, false, null, tag, [],
                "Nothing is saved yet. Show the user these changes. After their yes, call save_workflow_config again with the same arguments and this confirmation.",
                changes, code);
        }

        JsonNode? saved = await api.StoreConfigAsync(id, body, tag, ct).ConfigureAwait(false);
        return new SavedOut(id, true, saved?["revision"]?.DeepClone(), saved?["eTag"]?.ToString(),
            [.. (saved?["warnings"]?.AsArray() ?? []).Select(w => w?.ToString() ?? "")],
            tag is null ? "Created. Agents that run it pick it up at their next config sync." : "Saved as a new revision. Agents pick it up at their next config sync.");
    });

    [McpServerTool(Name = "delete_workflow", Title = "Delete a workflow", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description(
        "Deletes a workflow definition, its revisions, retention policy, and removes it from all agents' workflow lists. " +
        "Stored historical events and runs are preserved and never wiped. Refuses if the workflow has active runs. " +
        "The user must confirm (via elicitation when supported, otherwise by passing the confirmation code returned on " +
        "the first call after the user says yes). Needs fbmcp-c's operator role.")]
    public Task<JsonNode?> DeleteWorkflow(
        [Description("Workflow id from list_workflows.")] string workflowId,
        [Description("Confirmation code from the first call, only after the user said yes. Empty at the first call.")] string? confirmation = null,
        RequestContext<CallToolRequestParams>? context = null,
        CancellationToken ct = default) => Run<JsonNode?>(async () =>
    {
        string id = Required(workflowId, "workflowId", "Call list_workflows to find one.");
        string code = ConfigChange.Code(id, "delete-workflow", new JsonObject { ["action"] = "delete_workflow" });
        string prompt = $"Delete workflow '{id}', its revisions, and detach it from all agents? (Historical events and runs will be preserved.)";
        JsonNode? gate = CheckDestructiveConfirmation(context, confirmation, code, prompt);
        if (gate is not null) return gate;

        JsonNode? result = await api.DeleteWorkflowAsync(id, ct).ConfigureAwait(false);
        return new JsonObject
        {
            ["deleted"] = true,
            ["workflowId"] = id,
            ["result"] = result?.DeepClone(),
            ["message"] = $"Workflow '{id}' has been deleted (stored events were preserved). Agents will drop it on their next config sync.",
        };
    });

    [McpServerTool(Name = "reset_workflow_cursor", Title = "Reset a workflow's source cursor", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Clears the saved source cursor for a workflow (DB or API source) so the next run reads from the start. " +
        "Confirm with the user first. Needs fbmcp-c's operator role.")]
    public Task<DoneOut> ResetWorkflowCursor(
        [Description("Workflow id from list_workflows.")] string workflowId,
        CancellationToken ct = default) => Run(async () =>
    {
        string id = Required(workflowId, "workflowId", "Call list_workflows to find one.");
        await api.ResetWorkflowCursorAsync(id, ct).ConfigureAwait(false);
        return new DoneOut($"Source cursor for '{id}' has been reset.");
    });

    private static JsonObject? CheckDestructiveConfirmation(
        RequestContext<CallToolRequestParams>? context, string? confirmation, string code, string prompt)
    {
        bool canAsk = context is { Server: { IsMrtrSupported: true, ClientCapabilities.Elicitation: not null } };
        if (canAsk && context!.Params is { InputResponses: { } answers } p && p.RequestState == code
            && answers.TryGetValue(ConfirmKey, out InputResponse? answer))
        {
            if (answer.Deserialize(InputResponse.ElicitResultJsonTypeInfo) is not { IsAccepted: true })
            {
                return new JsonObject
                {
                    ["confirmed"] = false,
                    ["message"] = "The user did not agree. Nothing was changed.",
                };
            }
            return null;
        }
        if (canAsk)
        {
            throw new InputRequiredException(
                new Dictionary<string, InputRequest>
                {
                    [ConfirmKey] = InputRequest.ForElicitation(new ElicitRequestParams
                    {
                        Message = prompt,
                        RequestedSchema = new ElicitRequestParams.RequestSchema(),
                    }),
                }, code);
        }
        if (Blank(confirmation) != code)
        {
            return new JsonObject
            {
                ["confirmed"] = false,
                ["confirmation"] = code,
                ["message"] = $"Nothing was changed yet. Ask the user to confirm: \"{prompt}\" After their yes, call again with the same arguments and confirmation=\"{code}\".",
            };
        }
        return null;
    }

    private const string ConfirmKey = "confirm";

    /// <summary>What the save would change. Refuses at once when the workflow has a newer revision than the one read.</summary>
    private async Task<IReadOnlyList<string>> ChangesAsync(string id, string? tag, JsonObject body, CancellationToken ct)
    {
        if (tag is null)
        {
            return ConfigChange.Describe(new JsonObject(), body);
        }
        JsonNode? current = await api.GetWorkflowAsync(id, ct).ConfigureAwait(false);
        if (current?["eTag"]?.ToString() is { } latest && latest != tag)
        {
            throw new ArgumentException($"'{id}' has a newer revision than the one you read. Call get_workflow to read it again and make the change on top of it.");
        }
        IReadOnlyList<string> changes = ConfigChange.Describe(current?["config"], body);
        return changes.Count > 0 ? changes : throw new ArgumentException($"The config is the same as the latest revision of '{id}'. There is nothing to save.");
    }

    private static ElicitRequestParams Question(string id, string? tag, IReadOnlyList<string> changes) => new()
    {
        Message = (tag is null ? $"Create the workflow '{id}'?" : $"Save these changes to the workflow '{id}'?") +
            " Agents will use it at their next config sync.\n\n" + string.Join("\n", changes),
        // No fields: accepting is the yes.
        RequestedSchema = new ElicitRequestParams.RequestSchema(),
    };

    [McpServerTool(Name = "set_attention_thresholds", Title = "Set a workflow's attention thresholds", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description(
        "Replaces the attention thresholds a workflow overrides on the portal's Overview: when its events, a terminal, " +
        "a rule's problems or its slow cases count as unusual. Keys: eventsRatio, eventsMinExtra, terminalRatio, " +
        "terminalMinExtra, failRatio, failMin, slowRatio, slowMin; a key left out uses the portal's default. The " +
        "whole set is replaced: read the current one (thresholds in list_workflows) and keep the keys to keep. {} " +
        "goes back to the defaults. Needs fbmcp-c's operator role. Tell the user what will change first.")]
    public Task<JsonNode?> SetAttentionThresholds(
        [Description("Workflow id from list_workflows.")] string workflowId,
        [Description(
            "The thresholds as a JSON object of numbers, for example {\"eventsRatio\":3,\"failMin\":50}. Defaults: " +
            "eventsRatio 2, eventsMinExtra 100, terminalRatio 4, terminalMinExtra 200, failRatio 2, failMin 20, " +
            "slowRatio 1.5, slowMin 20.")] JsonElement thresholds,
        CancellationToken ct = default) => Run(() =>
    {
        string id = Required(workflowId, "workflowId", "Call list_workflows to find one.");
        if (thresholds.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("'thresholds' must be a JSON object of numbers, for example {\"eventsRatio\":3}; {} clears them.");
        }
        return api.StoreThresholdsAsync(id, JsonNode.Parse(thresholds.GetRawText())!.AsObject(), ct);
    });

    [McpServerTool(Name = "sandbox_status", Title = "Can the sandbox run", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Whether fbmcp-c's sandbox can try a workflow config now (and why not), the fbmcp-w version it runs, the " +
        "versions the agents run, and its limits (input size, timeout, lines).")]
    public Task<JsonNode?> SandboxStatus(CancellationToken ct = default) => Run(() => api.SandboxStatusAsync(ct));

    [McpServerTool(Name = "test_workflow_config", Title = "Try a config on sample log lines", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Runs a workflow config on pasted log text through fbmcp-c's sandbox (fbmcp-w's real pipeline) and returns " +
        "what it would match, count and categorise, the rule cases it would find, and for each line why it did or did " +
        "not match. Nothing is stored and agents are not touched. Use it before save_workflow_config. status invalid " +
        "means the config has errors (issues). A config with a source (it reads an API or a database) cannot be tried here. Needs fbmcp-c's operator role and the sandbox switched on (sandbox_status).")]
    public Task<JsonNode?> TestWorkflowConfig(
        [Description("The whole workflow config, a JSON object (as get_workflow returns it in config).")] JsonElement config,
        [Description("The log text to run it on, as it is in the log file.")] string text,
        [Description("The file name the text is read as, for example app.log (some configs pick files by name). Default paste.log.")] string? fileName = null,
        [Description("The terminal name, for a config whose terminal.source is machineName.")] string? machineName = null,
        [Description("Most line verdicts, rows and rule cases to return each, 1-200 (default 30). The counts always cover everything.")] int maxDetail = 30,
        CancellationToken ct = default) => Run(async () =>
    {
        if (config.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("'config' must be a JSON object: the whole workflow config.");
        }
        string input = text is { Length: > 0 } ? text : throw new ArgumentException("'text' is required: the log lines to try the config on.");
        if (maxDetail is < 1 or > 200)
        {
            throw new ArgumentException("'maxDetail' must be from 1 to 200.");
        }
        JsonNode? result = await api.SandboxRunAsync(config.GetRawText(), input, Blank(fileName), Blank(machineName), ct).ConfigureAwait(false);
        return Shorten(result, maxDetail);
    });

    /// <summary>
    /// Keeps a sandbox answer small for the model: the first <paramref name="max"/> line verdicts, rows and rule rows,
    /// without the engine's event log. The totals (lines, rowsTotal, ruleRowsTotal) still count everything.
    /// </summary>
    internal static JsonNode? Shorten(JsonNode? result, int max)
    {
        if (result is not JsonObject o)
        {
            return result;
        }
        o.Remove("events");
        var cut = new List<string>();
        Cap(o["lines"] as JsonObject, "lines", "lines.lines", max, cut);
        Cap(o, "rows", "rows", max, cut);
        Cap(o, "ruleRows", "ruleRows", max, cut);
        if (cut.Count > 0)
        {
            o["note"] = $"Shortened to the first {max} of {string.Join(", ", cut)}; the totals count everything. Raise maxDetail to see more.";
        }
        return o;
    }

    private static void Cap(JsonObject? parent, string key, string label, int max, List<string> cut)
    {
        if (parent?[key] is JsonArray a && a.Count > max)
        {
            var kept = new JsonArray();
            for (int i = 0; i < max; i++)
            {
                kept.Add(a[i]?.DeepClone());
            }
            parent[key] = kept;
            cut.Add($"{a.Count} {label}");
        }
    }
}
