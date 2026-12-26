<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# The fbmcp system, seen from fbmcp-ai

fbmcp finds events in log files that sit inside archives on many machines, and records in APIs and databases, and shows them to people. The whole
system, with every repository and every flow, is described in daph's
[system architecture](../../daph/docs/system.md). This page shows where fbmcp-ai fits in it.

## Where fbmcp-ai sits

```mermaid
flowchart LR
  subgraph agents["Agent machines"]
    w["fbmcp-w + libfbme, libfbmp,<br/>libfbma, libfbmq, libfbmdr"]
  end
  subgraph server["Server side"]
    c["fbmcp-c<br/>operator API /api/v1"]
    pg[("PostgreSQL")]
    kc["Keycloak"]
    a["fbmcp-a"]
    assist["fbmcp-assist"]
    query["fbmcp-query"]
    admin["fbmcp-admin"]
    crud["fbmcp-crud"]
    houses["fbmcp-houses-mcp<br/>(real-estate)"]
  end
  daph["daph (browser)"]
  mcpc["MCP clients"]
  llm["Model"]
  subgraph dev["An AI agent's machine"]
    local["fbme-mcp, fbmp-mcp,<br/>fbmdr-mcp, fbmcp-w-mcp"]
    files[("archives, logs, JSON")]
  end

  w -- "agent + ingest APIs" --> c
  c --> pg
  daph -- "/api/v1" --> c
  daph -- "AI mode: /v1/chat, /v1/settings" --> assist
  assist -- MCP --> query
  assist -- "tiles/check, notes per vertical" --> c
  assist --> llm
  c -. "AI summary of an automatic report" .-> assist
  query -- "GET /api/v1" --> c
  admin -- "/api/v1" --> c
  admin -- "/v1/settings" --> assist
  mcpc -- "MCP /mcp or /mcp/{domain}" --> query
  mcpc -- MCP --> houses
  assist -- "MCP (questions about own houses)" --> houses
  houses -- "GET /api/v1" --> crud
  houses -. "token check, exchange" .-> a
  mcpc -- MCP --> admin
  mcpc -- "MCP stdio" --> local
  local --> files
  assist -. "token check, exchange" .-> a
  query -. "token check, exchange" .-> a
  admin -. "token check, exchange" .-> a
  a -. "JWKS, exchange, users" .-> kc
  daph -. "sign-in" .-> kc
  mcpc -. "sign-in (fbmcp-mcp-client)" .-> kc
```

Before a client has any of this, the skills of [fbmcp-onboarding](../platform/fbmcp-onboarding/README.md) look at their data, write the
report, and set up these parts. They run in Claude Code on our side, and reach the system only through the MCP servers above.

## What fbmcp-ai relies on

| Part | What fbmcp-ai uses | Pinned by |
|---|---|---|
| fbmcp-c | The operator API `/api/v1/` (reads, `reports`, configs, agents, licenses, sandbox, `tiles/check`, `assistant/prompts`) | Contract tests against `fbmcp-c/docs/api/operator.openapi.json` |
| fbmcp-c | A workflow's domain (`preset` on `/api/v1/workflows`, and `?preset=`) | The same contract tests |
| fbmcp-crud | The real-estate API, for fbmcp-houses-mcp (GET only) | Contract tests against `fbmcp-crud/real-estate/docs/api/real-estate.openapi.json` |
| fbmcp-a | Token checks, token exchange for fbmcp-c, fbmcp-assist and fbmcp-crud, and the signed-in user's roles | fbmcp-a's `/internal/v1` (pinned by each service's settings) |
| Keycloak | Sign-in for daph and MCP clients; it owns users and the `fbmcp-a` client's roles | The realm in `fbmcp-docker/keycloak/fbmcp-realm.json` |
| daph | Calls fbmcp-assist's `/v1/` API | `assist/fbmcp-assist/docs/api.md` |
| fbme, fbmp, fbmdr | Their C APIs through their own C# bindings, for the local MCP servers | Each server's `--check` |
| fbmcp-w | Its pipeline, for fbmcp-w-mcp only | fbmcp-w-mcp's tests |
| fbmcp-workflows | The field names of the shipped workflows, in fbmcp-onboarding's `fit.json` files | By hand: no test compares them |
| fbmcp-docker | Builds and runs the services beside fbmcp-c and fbmcp-crud | `docker-compose.yml` |

## Boundaries

- fbmcp-ai never talks to agents and never reads the database.
- fbmcp-c and fbmcp-assist decide what each user may read or change. The services act as the signed-in user, with the
  same roles (`viewer`, `operator`, `admin`) as in daph. fbmcp-admin also turns viewers away at the door, and takes
  only tokens of MCP clients that asked for its optional scope `fbmcp-admin`.
- fbmcp-assist sends questions only to model hosts the operator listed (`Llm:AllowedHosts`, plus OpenAI, Anthropic and
  the configured `Llm:BaseUrl`), and limits each user to `RateLimit:ChatPerMinute` turns a minute.
- The model only proposes tile specs. daph reads every number from fbmcp-c with the user's own token.
- The local MCP servers are not part of an installation. They run where the AI agent runs, on its files. fbmcp-w-mcp checks workflows that read an API or a database, but never runs
  them.
- A domain endpoint narrows what the user sees; it never widens it. fbmcp-c still checks every call.

See [architecture.md](architecture.md) for the inside of fbmcp-ai.
