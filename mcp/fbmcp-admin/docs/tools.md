<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# Tools

Every tool calls fbmcp-c or fbmcp-assist as the signed-in user. Answers pass through as the services send them: their DTOs (fbmcp-c's `docs/api/operator.openapi.json`, fbmcp-assist's `docs/api.md`) are the contract. A refused call comes back as a tool error that says why, for example a missing role or a newer revision.

## Workflows and rules

| Tool | Arguments | Calls |
|---|---|---|
| `list_workflows` | none | `GET /api/v1/workflows`, all pages |
| `get_workflow` | `workflowId` | `GET /api/v1/workflows/{id}`: the latest revision, its `config` and `eTag` |
| `list_revisions` | `workflowId` | `GET /api/v1/workflows/{id}/revisions`, without the configs |
| `get_revision` | `workflowId`, `revision` | `GET /api/v1/workflows/{id}/revisions/{revision}`, with its config |
| `diff_revisions` | `workflowId`, `from`, `to` | `GET /api/v1/workflows/{id}/diff` |
| `list_rules` | `workflow` (optional) | `GET /api/v1/rules` |
| `workflow_help` | `section` (optional) | nothing: the guide and the schema are in the server |
| `save_workflow_config` | `workflowId`, `config` (the whole JSON object), `eTag`, `confirmation` | `PUT /api/v1/workflows/{id}/config` with `If-Match: <eTag>`; without `eTag`, `If-None-Match: *` (create only) |
| `set_attention_thresholds` | `workflowId`, `thresholds` (a JSON object of numbers) | `PUT /api/v1/workflows/{id}/thresholds`. Replaces the whole set; `{}` goes back to the defaults |
| `sandbox_status` | none | `GET /api/v1/sandbox/status` |
| `preview_rule` | `workflowId`, `condition` (one item of `rules.conditions`) | `POST /api/v1/rules/preview`. Nothing is stored |
| `test_workflow_config` | `config`, `text`, `fileName`, `machineName`, `maxDetail` (1-200, default 30) | `POST /api/v1/sandbox/run` (multipart form, pasted text). Nothing is stored |

Business rules are the `rules` section of a workflow's config: change them with `get_workflow`, then `save_workflow_config`. A save that is not on top of the latest revision gets 412, and the tool says to read again. The answer holds the new revision, its `eTag`, and fbmcp-c's warnings.

### Confirming a save

`save_workflow_config` never saves at the first call. It works out what would change against the latest revision, and then:

- **The client can ask its user** (MCP elicitation with multi round-trip requests): the server sends the question with the changes, and saves only when the user accepts. A `confirmation` from the model is ignored.
- **It cannot:** the answer has `saved: false`, the `changes` and a `confirmation` code. A second call with the same arguments and that code saves. The code stands for exactly that workflow, revision and config, so any other config is asked about again.

The second way makes sure the changes are shown to the assistant before a save, but the server cannot see whether the user said yes. The client's own approval of tool calls is the protection there. An unchanged config, or one read from an older revision, is refused before anyone is asked.

Attention thresholds decide when the portal's Overview calls a workflow unusual. Keys: `eventsRatio`, `eventsMinExtra`, `terminalRatio`, `terminalMinExtra`, `failRatio`, `failMin`, `slowRatio`, `slowMin`; fbmcp-c refuses other keys and values below each key's minimum. The current set is `thresholds` in `list_workflows`. Needs the operator role.

`test_workflow_config` runs a config through fbmcp-w's real pipeline in fbmcp-c's sandbox (fbmcp-c `docs/features/sandbox.md`). It needs the operator role and the sandbox switched on. The answer is fbmcp-c's, shortened: the first `maxDetail` line verdicts (`lines.lines`), rows and rule rows, without the engine's event log; `lines`, `rowsTotal` and `ruleRowsTotal` still count everything. `status` `invalid` lists the config's `issues`. fbmcp-c allows a few runs per user per minute (429).

## Agents and credentials

| Tool | Arguments | Calls |
|---|---|---|
| `list_agents` | none | `GET /api/v1/agents` |
| `get_agent` | `agentId` | `GET /api/v1/agents/{id}` |
| `register_agent` | `agentId`, `displayName` | `POST /api/v1/agents` |
| `disable_agent`, `enable_agent` | `agentId` | `POST /api/v1/agents/{id}/disable` or `/enable` |
| `list_credentials` | `agentId` | `GET /api/v1/agents/{id}/credentials` |
| `issue_credential` | `agentId`, `name`, `expiresAt` | `POST /api/v1/agents/{id}/credentials`. The answer's `token` is shown once |
| `revoke_credential` | `credentialId` | `POST /api/v1/credentials/{id}/revoke` |

## Licenses

| Tool | Arguments | Calls |
|---|---|---|
| `list_licenses` | none | `GET /api/v1/licenses` |
| `upload_license` | `product` (`fbmcp-c` or `daph`), `license` | `PUT /api/v1/licenses/{product}` |

## AI mode

| Tool | Arguments | Calls |
|---|---|---|
| `get_ai_mode` | none | `GET /v1/settings`: `enabled`, provider, address, model, `cloud`, whether a key is saved |
| `set_ai_model` | `provider`, `baseUrl`, `model`, `cloud`, `apiKey`, each optional | `PUT /v1/settings`, only the fields given. Switches AI mode on |
| `test_ai_model` | as `set_ai_model` | `POST /v1/settings/test`, nothing saved |
| `list_ai_models` | `baseUrl`, `apiKey` | `POST /v1/settings/models`, nothing saved |
| `switch_ai_off` | none | `DELETE /v1/settings` |

## Who

| Tool | Arguments | Calls |
|---|---|---|
| `whoami` | none | fbmcp-a `GET /v1/me` |
