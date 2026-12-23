<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# fbmcp-admin

fbmcp-admin is an MCP server that configures the fbmcp portal (daph). An AI assistant can read and change workflow configs and their business rules, try a config on sample log lines, set the Overview's attention thresholds per workflow, agents and their credentials, licenses, and daph's AI mode (on or off, and which model answers).

```
MCP client ──MCP over HTTP (Keycloak token for fbmcp-admin)──▶ fbmcp-admin ──/api/v1──────▶ fbmcp-c
                                                                     └────────/v1/settings──▶ fbmcp-assist
```

ASP.NET Core on .NET 10 with the official C# MCP SDK. Stateless Streamable HTTP at `/mcp`.

## What it does and does not do

- It acts as the signed-in user and keeps nothing. It lets in only users with the fbmcp-c role operator or admin (the token's `resource_access.fbmcp-c.roles`); viewers get 403. fbmcp-c and fbmcp-assist still check the user's roles on every call, exactly as they do for daph.
- It changes the same things daph's Settings pages change, through the same APIs. So a change made here shows in daph, with the same revisions and audit.
- It does not change dashboards, start runs, or read matched rows. For questions about the data, use [fbmcp-query](../fbmcp-query).
- The tools that change something say so in their MCP annotations (`readOnlyHint: false`), and the ones that cannot be undone or that cut something off are marked destructive. The server's instructions ask the assistant to confirm those with the user first. Saving a config goes further: the server itself asks the user, or answers with the changes first ([docs/tools.md](docs/tools.md#confirming-a-save)).
- It is enough on its own to make a rule from pasted log lines: `workflow_help` explains the format and `test_workflow_config` tries it. The skill [fbmcp-rule-from-logs](../../platform/fbmcp-admin/skills/fbmcp-rule-from-logs/SKILL.md) has the steps. Whole archives on a user's disk need the local servers.

## Tools

| Tool | Does | Role (checked by) |
|---|---|---|
| `list_workflows`, `get_workflow`, `list_revisions`, `get_revision`, `diff_revisions`, `list_rules` | Read workflows, their configs (with the rules section) and attention thresholds, revisions and diffs | viewer (fbmcp-c) |
| `workflow_help` | How a config or a rule is written: a guide, and the JSON Schema of one section | operator (the door) |
| `save_workflow_config` | Saves a whole config as a new revision, only on top of the revision read (`eTag`), or creates a new workflow. The user confirms first ([how](docs/tools.md#confirming-a-save)) | operator (fbmcp-c) |
| `set_attention_thresholds` | Replaces the thresholds that make the Overview call a workflow unusual | operator (fbmcp-c) |
| `preview_rule` | Tries a rule about a value on the stored data: how many cases it would find; nothing stored | operator (fbmcp-c) |
| `sandbox_status`, `test_workflow_config` | Runs a config on pasted log lines in fbmcp-c's sandbox: what it matches, counts and why; nothing stored | operator (fbmcp-c) |
| `list_agents`, `get_agent` | Agents: online, disabled, version, workflows | viewer (fbmcp-c) |
| `register_agent`, `enable_agent`, `disable_agent` | Register, enable or disable an agent | admin (fbmcp-c) |
| `list_credentials`, `issue_credential`, `revoke_credential` | An agent's credentials. A new token is shown once | admin (fbmcp-c) |
| `list_licenses`, `upload_license` | Licenses of fbmcp-c, daph and every agent; install one for fbmcp-c or daph | viewer / admin (fbmcp-c) |
| `get_ai_mode`, `set_ai_model`, `test_ai_model`, `list_ai_models` | Whether AI mode is on, and its model. Setting a model switches AI mode on | admin (fbmcp-assist) |
| `switch_ai_off` | Switches AI mode off for everyone: stops running answers, closes the model's connections, wipes the saved address, model and API key | admin (fbmcp-assist) |
| `whoami` | The signed-in user and roles | any |

Details: [docs/tools.md](docs/tools.md).

## AI mode

AI mode is off until a model is set up: a local server's address and model, or an API key. `switch_ai_off` does what daph's "Switch AI mode off" does ([fbmcp-assist](../../assist/fbmcp-assist/README.md#models)). It stays off after a restart, and the deployment's own model settings are ignored until `set_ai_model` saves a model and key again.

An API key given to `set_ai_model` passes through the MCP client and its model before it reaches fbmcp-assist. To keep a key away from an assistant, enter it in daph (Settings > AI model) instead.

## Sign-in

As [fbmcp-query](../fbmcp-query/docs/auth.md):

- MCP clients sign in with the public client `fbmcp-mcp-client` and ask for the optional scope `fbmcp-admin` (advertised in the protected resource metadata). Only that scope adds the audience `fbmcp-admin`; `fbmcp-docker/keycloak/sync-realm.sh` creates it.
- fbmcp-a checks the token (audience `fbmcp-admin`) and lets in only operators and admins of the fbmcp roles. fbmcp-admin never forwards the token: it asks fbmcp-a for one for `fbmcp-c` and one for `fbmcp-assist`, of the same user with the same roles.
- The `fbmcp-admin` client is only an audience; it holds no secret and no token exchange.

## Build, test, run

```sh
dotnet build fbmcp-admin.slnx
dotnet test fbmcp-admin.slnx
dotnet run --project src/Fbmcp.Admin     # http://localhost:5110/mcp
```

- `dotnet run` needs fbmcp-a, Keycloak, fbmcp-c and (for the AI mode tools) fbmcp-assist, for example from [fbmcp-docker](../../../fbmcp-docker).
- Put the shared secret in `src/Fbmcp.Admin/appsettings.Local.json` (not committed): `{"Auth":{"ServiceSecret":"..."}}`.
- `src/Fbmcp.Admin/Schema/workflow.schema.json` is a copy of fbmcp-w's `docs/schema/workflow.schema.json`. A test compares them when fbmcp-w is next to this repository; copy it again when the config format changes.
- The contract test checks every fbmcp-c call against `fbmcp-c/docs/api/operator.openapi.json` in the sibling repository (or in `$FBMCP_SRC`).
- In Docker, fbmcp-docker runs it as the `fbmcp-admin` service on port 5110.

Add it to an MCP client as a remote (HTTP) server at `http://localhost:5110/mcp`; the client signs in at Keycloak when it first connects. For Claude Code:

```sh
claude mcp add --transport http fbmcp-admin http://localhost:5110/mcp
```

## Settings

| Setting | Meaning | Default |
|---|---|---|
| `FbmcpC:BaseUrl`, `FbmcpC:Timeout` | fbmcp-c's address; per call | `http://localhost:5080`, 30 s |
| `Assist:BaseUrl` | fbmcp-assist's address. Empty: the AI mode tools say it is not configured | `http://localhost:5100` |
| `Assist:Audience`, `Assist:Timeout` | fbmcp-assist's client id; per call | `fbmcp-assist`, 90 s |
| `Auth:ServiceUrl`, `Auth:ServiceSecret` | fbmcp-a's address and the shared secret | required |
| `Auth:Audience` | The audience of this server's tokens | `fbmcp-admin` |
| `Keycloak:Authority` | The realm, as MCP clients see it (the sign-in address in the metadata) | `http://localhost:8080/realms/fbmcp` |
| `Mcp:PublicUrl` | The MCP endpoint as clients reach it (OAuth metadata) | `http://localhost:5110/mcp` |
