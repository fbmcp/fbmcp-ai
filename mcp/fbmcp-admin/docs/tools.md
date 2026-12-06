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
| `diff_revisions` | `workflowId`, `from`, `to` | `GET /api/v1/workflows/{id}/diff` |
| `list_rules` | `workflow` (optional) | `GET /api/v1/rules` |
| `save_workflow_config` | `workflowId`, `config` (the whole JSON object), `eTag` | `PUT /api/v1/workflows/{id}/config` with `If-Match: <eTag>`; without `eTag`, `If-None-Match: *` (create only) |

Business rules are the `rules` section of a workflow's config: change them with `get_workflow`, then `save_workflow_config`. A save that is not on top of the latest revision gets 412, and the tool says to read again. The answer holds the new revision, its `eTag`, and fbmcp-c's warnings.

## Agents and credentials

| Tool | Arguments | Calls |
|---|---|---|
| `list_agents` | none | `GET /api/v1/agents` |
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
| `whoami` | none | `GET /api/v1/me` |
