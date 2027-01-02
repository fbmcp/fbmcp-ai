# `fbmcp-admin`

`mcp/fbmcp-admin` (`Fbmcp.Admin`) is an ASP.NET Core Streamable HTTP MCP server listening on port `5110` for configuring `fbmcp-c` and `fbmcp-assist` as a signed-in administrator.

## Endpoints and Authorization

| Route | Auth | Purpose |
|---|---|---|
| `GET /health` | Anonymous | Returns `{ "status": "ok" }`. |
| `/mcp` (from `Mcp:PublicUrl`) | `administration.use` (`fbmcp-admin`) | Streamable HTTP MCP endpoint. Rejects the tokens of viewers and operators before any tool runs. |
| `/.well-known/oauth-protected-resource/...` | Anonymous | RFC 9728 metadata pointing to `Keycloak:Authority` with scopes `openid` and `fbmcp-admin`. |

Downstream HTTP clients exchange the incoming user token via `fbmcp-a`:
- `OperatorClient` exchanges for audience `fbmcp-c` (`FbmcpC:BaseUrl`, default `https://localhost:5081`, timeout `30s`).
- `AssistClient` exchanges for audience `Assist:Audience` (default `fbmcp-assist`, `Assist:BaseUrl`, timeout `90s`).

Every write operation is additionally authorized by `fbmcp-c` or `fbmcp-assist` using the user's roles in the exchanged token.

## Workflow Save Confirmation and Optimistic Concurrency

`save_workflow_config` never saves on an unconfirmed call:
1. **Revision check**: Updates require the `eTag` returned by `get_workflow`. If `fbmcp-c` holds a newer revision, the save is rejected. Omitting `eTag` creates a new workflow and fails if the ID already exists.
2. **Diff and deterministic code**: `ConfigChange.Describe` computes up to 25 human-readable JSON path changes (e.g. `/rules/entries/0/within: "5m" -> "10m"`). `ConfigChange.Code` computes a 16-hex-character SHA-256 hash over `workflowId`, `eTag`, and key-sorted JSON.
3. **Confirmation path**:
   - If the MCP client supports elicitation (`IsMrtrSupported` and `ClientCapabilities.Elicitation`), the server raises `InputRequiredException` with an elicitation prompt listing the exact diff and saves only if the user accepts.
   - Otherwise, the first call returns `saved: false`, `changes`, and `confirmation` (the hash code). The client must show the diff to the user and repeat the exact call with `confirmation` set to that code.

## MCP Tools

### Workflows, Rules, and Sandbox (`WorkflowTools`, `HelpTools`)
- `list_workflows` (read-only) — Lists configured workflows.
- `get_workflow` (read-only) — Reads a workflow's current config and `eTag`.
- `list_revisions` (read-only) — Lists saved revisions of a workflow.
- `get_revision` (read-only) — Reads a specific revision.
- `diff_revisions` (read-only) — Compares two revisions.
- `list_rules` (read-only) — Lists rules across workflows.
- `preview_rule` (read-only) — Evaluates a candidate condition rule against stored data.
- `save_workflow_config` (write, confirmation-gated) — Creates or updates a workflow config as a new revision.
- `delete_workflow` (destructive, confirmation-gated) — Deletes a workflow definition, its revisions, retention policy, and agent assignments while preserving stored historical events and runs.
- `reset_workflow_cursor` (destructive) — Clears a workflow's saved source cursor so the next run reads from the start.
- `set_attention_thresholds` (write, idempotent) — Replaces a workflow's Overview attention thresholds.
- `sandbox_status` (read-only) — Reports whether `fbmcp-c`'s embedded `fbmcp-w` sandbox is available.
- `test_workflow_config` (read-only) — Runs a candidate workflow config against sample log lines in the sandbox.
- `workflow_help` (read-only) — Returns reference guidance and schema details (`Schema/workflow.schema.json`) for authoring configs and rules.

### Agents and Credentials (`AgentTools`)
- `list_agents` (read-only), `get_agent` (read-only)
- `register_agent` (write), `disable_agent` (destructive), `enable_agent` (write), `set_agent_workflows` (write, idempotent)
- `list_credentials` (read-only), `issue_credential` (write), `revoke_credential` (destructive)

### Licenses (`LicenseTools`)
- `list_licenses` (read-only), `upload_license` (write)

### AI Mode (`AiModeTools`)
Calls `fbmcp-assist` `/v1/settings/*` (requires `Assist:BaseUrl`):
- `get_ai_mode` (read-only)
- `set_ai_model` (write)
- `test_ai_model` (read-only, open-world)
- `list_ai_models` (read-only, open-world)
- `switch_ai_off` (destructive)

### AI for Guests' Texts (`GuestAiTools`)
Calls `/api/v1/ai/reviews` of `fbmcp-crud-real-estate` (`GuestTexts:ReviewsUrl`) and `/api/v1/ai/messages` of `fbmcp-messages` (`GuestTexts:MessagesUrl`). Every tool takes `texts`: `reviews` or `messages`. When the address is empty, the tool says that the service is not configured.
- `get_guest_ai` (read-only) — Whether it is on, the model, and the servers that the texts go to.
- `set_guest_ai_model` (destructive) — Saves the model. Another server than before switches the work off.
- `test_guest_ai_model` (read-only, open-world), `list_guest_ai_models` (read-only, open-world)
- `switch_guest_ai` (destructive) — On or off. Switching on needs `hosts`, the servers that the user said yes to; the service refuses others. Only the texts of owners who agreed in the portal are read.
- `delete_guest_ai_model` (destructive) — Switches the work off and deletes the saved model and key.

### Monitoring Operations (`MonitoringAdminTools`)
- `acknowledge_alert` (write), `resolve_alert` (write)
- `create_silence` (write), `delete_silence` (destructive)
- `create_change_event` (write)
- `deliver_report` (write, open-world) — Delivers a report to configured notification channels.

### System (`SystemTools`)
- `whoami` (read-only) — Returns the signed-in user's identity and roles.
