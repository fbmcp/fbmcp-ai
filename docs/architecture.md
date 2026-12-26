<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# fbmcp-ai architecture

fbmcp-ai gives AI access to the fbmcp system, per domain. It holds eight independent .NET 10 projects, each with its
own solution and tests. None of them references another one. They are released together, with one version
(`.github/workflows/release.yml`). They fall into three groups:

- **Services beside fbmcp-c** (ASP.NET Core, Streamable HTTP). They act as the signed-in user and keep no data.
  - `assist/fbmcp-assist`: the backend of daph's AI mode.
  - `mcp/fbmcp-query`: reads fbmcp-c's data (read-only).
  - `mcp/fbmcp-admin`: configures the portal.
- **Local MCP servers** (stdio, on the AI agent's own machine). They run the native libraries on local files.
  - `mcp/fbme-mcp`, `mcp/fbmp-mcp`, `mcp/fbmdr-mcp`: one library each.
  - `mcp/fbmcp-w-mcp`: fbmcp-w's whole workflow pipeline.
- **Domain servers** (ASP.NET Core, Streamable HTTP), for a domain with its own backend.
  - `domains/real-estate/mcp/fbmcp-houses-mcp`: a user's own houses, read from fbmcp-crud (read-only).

The shared projects know no domain. What is about one domain lives in `domains/<id>/`: its texts for the chat, its
skills, its own servers and its Claude Code plugin ([domains/README.md](../domains/README.md)). `platform/` holds the
plugins for the shared servers, and `platform/fbmcp-onboarding`: skills and Python scripts, no server
([below](#onboarding-a-client)). `.claude-plugin/marketplace.json` lists every plugin.

For the system around it see [system.md](system.md).

## Context

```mermaid
flowchart LR
  daph["daph (browser)"]
  mcpc["MCP clients<br/>(Claude, IDEs, agents)"]
  kc["Keycloak"]
  a["fbmcp-a<br/>token checks, exchanges,<br/>users and roles"]
  c["fbmcp-c<br/>/api/v1"]
  crud["fbmcp-crud real-estate<br/>/api/v1"]
  llm["Model<br/>OpenAI-compatible or Claude API"]

  subgraph ai["fbmcp-ai"]
    subgraph svc["Services (HTTP)"]
      assist["fbmcp-assist :5100<br/>/v1/info, /v1/chat, /v1/settings,<br/>/v1/verticals, /v1/usage,<br/>/internal/v1/report-summary"]
      query["fbmcp-query :5090<br/>/mcp, /mcp/{domain} (read-only)"]
      admin["fbmcp-admin :5110<br/>/mcp (configure)"]
    end
    subgraph dom["Domains (domains/)"]
      packs["domain packs<br/>domain.json, assistant/, skills/,<br/>plugin"]
      houses["fbmcp-houses-mcp :5140<br/>/mcp (real-estate, read-only)"]
    end
    subgraph local["Local (stdio)"]
      memcp["fbme-mcp"]
      mpmcp["fbmp-mcp"]
      mdrmcp["fbmdr-mcp"]
      mwmcp["fbmcp-w-mcp"]
    end
  end

  libs["libfbme, libfbmp, libfbmdr<br/>(sibling repos, C# bindings)"]
  wsrc["fbmcp-w pipeline<br/>(sibling repo)"]
  files[("local archives, logs,<br/>JSON; --output folder")]

  daph -- "SSE chat, settings<br/>(token aud fbmcp-assist)" --> assist
  mcpc -- "MCP (token aud fbmcp-mcp)" --> query
  mcpc -- "MCP (token aud fbmcp-admin)" --> admin
  mcpc -- "MCP over stdio" --> local
  mcpc -- "MCP (token aud fbmcp-mcp)" --> houses
  assist -- "MCP (own houses)" --> houses
  houses -- "GET /api/v1" --> crud
  houses -. "token check, exchange" .-> a
  packs -. "compiled in" .-> assist

  assist -- "MCP, per answer" --> query
  assist -- "POST /api/v1/tiles/check,<br/>GET /api/v1/assistant/prompts" --> c
  assist -- "chat + tools" --> llm
  c -. "AI summary of an automatic report<br/>(own secret, no tools)" .-> assist
  query -- "GET /api/v1" --> c
  admin -- "/api/v1" --> c
  admin -- "/v1/settings" --> assist
  assist -. "token check, exchange" .-> a
  query -. "token check, exchange" .-> a
  admin -. "token check, exchange" .-> a
  a -. "JWKS, token exchange, users" .-> kc

  memcp --> libs
  mpmcp --> libs
  mdrmcp --> libs
  mwmcp --> wsrc
  wsrc --> libs
  local --> files
```

## Projects

| Project | Solution | Code | Tests |
|---|---|---|---|
| fbmcp-assist | `assist/fbmcp-assist/fbmcp-assist.slnx` | `src/Fbmcp.Assist` | `tests/Fbmcp.Assist.Tests` (scripted model, tile contract) |
| fbmcp-query | `mcp/fbmcp-query/fbmcp-query.slnx` | `src/Fbmcp.Query` | `tests/Fbmcp.Query.Tests` (operator API contract) |
| fbmcp-admin | `mcp/fbmcp-admin/fbmcp-admin.slnx` | `src/Fbmcp.Admin` | `tests/Fbmcp.Admin.Tests` |
| fbme-mcp | `mcp/fbme-mcp/fbme-mcp.slnx` | `src/Fbmcp.FbmeMcp` | `tests/Fbmcp.FbmeMcp.Tests` |
| fbmp-mcp | `mcp/fbmp-mcp/fbmp-mcp.slnx` | `src/Fbmcp.FbmpMcp` | `tests/Fbmcp.FbmpMcp.Tests` |
| fbmdr-mcp | `mcp/fbmdr-mcp/fbmdr-mcp.slnx` | `src/Fbmcp.FbmdrMcp` | `tests/Fbmcp.FbmdrMcp.Tests` |
| fbmcp-w-mcp | `mcp/fbmcp-w-mcp/fbmcp-w-mcp.slnx` | `src/Fbmcp.WorkerMcp` | `tests/Fbmcp.WorkerMcp.Tests` |
| fbmcp-houses-mcp | `domains/real-estate/mcp/fbmcp-houses-mcp/fbmcp-houses-mcp.slnx` | `src/Fbmcp.Houses` | `tests/Fbmcp.Houses.Tests` (fbmcp-crud API contract) |

Each project's own documentation: [fbmcp-assist](../assist/fbmcp-assist/README.md) ([api](../assist/fbmcp-assist/docs/api.md)),
[fbmcp-query](../mcp/fbmcp-query/docs/architecture.md), [fbmcp-admin](../mcp/fbmcp-admin/README.md) ([tools](../mcp/fbmcp-admin/docs/tools.md)),
[fbme-mcp](../mcp/fbme-mcp/docs/architecture.md), [fbmp-mcp](../mcp/fbmp-mcp/docs/architecture.md),
[fbmdr-mcp](../mcp/fbmdr-mcp/docs/architecture.md), [fbmcp-w-mcp](../mcp/fbmcp-w-mcp/docs/architecture.md),
[fbmcp-houses-mcp](../domains/real-estate/mcp/fbmcp-houses-mcp/docs/architecture.md).

## The services

The three services share one shape: ASP.NET Core minimal hosting, fbmcp-a's `Auth` scheme for incoming tokens (it
checks them and answers with the user and roles), and typed HTTP clients that put an exchanged token on every call
(`AddFbmcpAuthTokenHandler`).

```mermaid
flowchart TB
  subgraph assist["fbmcp-assist (src/Fbmcp.Assist)"]
    aprog["Program.cs<br/>fbmcp-a token check (aud fbmcp-assist),<br/>CORS for daph"]
    arate["ChatRateLimit.cs<br/>turns per user per minute"]
    achat["Chat/ChatEndpoints.cs<br/>GET /v1/info, /v1/verticals, /v1/usage,<br/>POST /v1/chat (chat, outline, section, rewrite)"]
    aturn["Chat/AssistTurn.cs<br/>SSE: step, text, tile, outline,<br/>section, error, done"]
    aprompt["Chat/Prompt.cs<br/>fixed or compact rules, mode rules,<br/>vertical, notes, scope"]
    avert["Chat/Verticals.cs<br/>shipped description per vertical"]
    anotes["Chat/PromptStore.cs<br/>installation notes from fbmcp-c,<br/>kept 1 minute"]
    aledger["Chat/UsageLedger.cs<br/>tokens per day, user and model;<br/>data/usage.json"]
    areport["Tools/ReportTools.cs<br/>propose_outline, write_section"]
    aset["Llm/SettingsEndpoints.cs<br/>GET/PUT/DELETE /v1/settings,<br/>POST /test, /check, /models"]
    asettings["Llm/ModelSettings.cs<br/>data/model-settings.json,<br/>allowed model hosts, model profile"]
    aclient["Llm/ModelClient.cs<br/>Microsoft.Extensions.AI;<br/>OpenAI-compatible or Anthropic SDK"]
    aqt["Tools/QueryTools.cs<br/>MCP client to fbmcp-query, one per answer"]
    atile["Tools/TileTool.cs + TileSchema.cs<br/>propose_tile → tiles/check"]
    atok["fbmcp-a client<br/>(Auth token service)"]
    aprog --> achat --> aturn
    achat --> arate
    achat --> aprompt
    achat --> aclient
    achat --> aqt
    achat --> atile
    achat --> areport
    aprompt --> avert
    achat --> anotes
    achat --> aledger
    anotes --> atok
    aprog --> aset --> asettings
    aclient --> asettings
    aqt --> atok
    atile --> atok
  end

  subgraph query["fbmcp-query (src/Fbmcp.Query)"]
    qprog["Program.cs<br/>MCP server, stateless HTTP"]
    qtools["Tools/*<br/>Overview, Report, Summary, Row, Rule, System"]
    qtr["TimeRange.cs"]
    qop["Api/OperatorClient.cs<br/>GET only"]
    qauth["fbmcp-a client<br/>(exchanged token handler)"]
    qprog --> qtools --> qop --> qauth
    qtools --> qtr
  end

  subgraph admin["fbmcp-admin (src/Fbmcp.Admin)"]
    dprog["Program.cs<br/>MCP server, stateless HTTP,<br/>scope fbmcp-admin"]
    droles["operator policy<br/>(from fbmcp-a)"]
    dtools["Tools/*<br/>Workflow, Agent, License, AiMode, System"]
    dop["Api/OperatorClient.cs<br/>/api/v1"]
    das["Api/AssistClient.cs<br/>/v1/settings"]
    dauth["fbmcp-a client<br/>(exchanged token handler)"]
    dprog --> droles --> dtools
    dtools --> dop --> dauth
    dtools --> das --> dauth
  end

  aqt -- "MCP" --> qprog
  das -- "HTTP" --> aset
```

### fbmcp-assist

- **Keeps no conversations.** daph sends the whole conversation, the tiles of the open dashboard and where the user
  is (`scope`), with each question. It writes two files: the model settings an admin chose (`Llm:SettingsFile`) and
  token counts per day and user (`Llm:UsageFile`), never questions or answers.
- **Fits the model.** A model profile (`small`, `medium`, `large`) sets the rules, tools and history the model gets, so
  small local models work too. Each vertical is a domain: its shipped description is compiled in from
  `domains/<id>/assistant/`, and the installation's notes come from fbmcp-c
  ([verticals-and-profiles.md](../assist/fbmcp-assist/docs/verticals-and-profiles.md)).
- **Reads one domain.** On a domain's dashboard the chat reads through fbmcp-query's `/mcp/{domain}`, so the model sees
  only that domain's workflows (`Query:ScopeByDomain`).
- **Drafts reports.** In `outline` and `section` mode the model proposes a report outline and writes one section at a
  time, with tiles fbmcp-c accepted; daph builds and exports the report.
- **Changes nothing.** The data tools are fbmcp-query's read-only tools, and the tile check stores nothing.
- **The model never supplies numbers.** `propose_tile` is checked at fbmcp-c (`POST /api/v1/tiles/check`). A good spec
  goes to daph as a `tile` event; daph reads the data itself. A wrong spec goes back to the model with the wrong fields.
  Attention and workflows tiles may carry `thresholds` when the user names their own limits; fbmcp-c checks them.
- **AI mode can be off.** No model set up, or an admin switched it off (`DELETE /v1/settings` wipes the address, model
  and key). Then `/v1/info` says `"enabled": false` and `/v1/chat` answers 409.

### fbmcp-query

Read-only MCP tools over fbmcp-c's operator API. Answers are kept small for the model: counts come from summaries,
lists are capped and say when they were cut. `build_report` passes on fbmcp-c's date-range report (`/api/v1/reports`)
with portal links, and on request the worst day hour by hour. A contract test checks every call against fbmcp-c's
`docs/api/operator.openapi.json`. See [its architecture](../mcp/fbmcp-query/docs/architecture.md).

`/mcp/{domain}` serves the same tools over one domain's workflows. A workflow's domain is fbmcp-c's `preset` of it.
Every call goes through one client (`Api/OperatorClient.cs`), which keeps other domains' workflows out of lists and
answers 404 for them. This is a filter, not a permission: the user's roles are the same on every endpoint
([domains.md](../mcp/fbmcp-query/docs/domains.md)).

### fbmcp-houses-mcp

Read-only MCP tools over fbmcp-crud's real-estate API: a user's houses, bookings, maintenance and ledger. It takes the
same tokens as fbmcp-query (audience `fbmcp-mcp`) and exchanges them for `fbmcp-crud`, so fbmcp-crud shows each user
only their own houses. See [its architecture](../domains/real-estate/mcp/fbmcp-houses-mcp/docs/architecture.md).

### fbmcp-admin

MCP tools that change what daph's Settings change: workflow configs and rules (tried in the sandbox first), attention
thresholds, agents and credentials, licenses, and AI mode. It checks no roles itself: fbmcp-c and fbmcp-assist check
them on every call. Tools that change something are marked `readOnlyHint: false`; those that cannot be undone are
marked destructive. `save_workflow_config` saves only after a confirmation (`Tools/ConfigChange.cs`), and
`workflow_help` answers from a copy of fbmcp-w's workflow schema (`Schema/`).

## Onboarding a client

`platform/fbmcp-onboarding` has three skills per domain. Each stage writes one JSON file into the client's folder, which is outside every
repository. `check.py` checks it before the next stage may start.

```mermaid
flowchart LR
  subgraph site["At the client"]
    exports[("exports")] --> prof["profile_data.py<br/>counts, sums, masked samples"]
  end
  prof --> x["xray.json"]
  fit["skills/xray-*/fit.json<br/>fields per dashboard figure"] --> check["check.py"]
  x --> check
  check --> p["pains.json"]
  x --> render["render_report.py"]
  p --> render --> report["report.docx / .pdf / .md"]
  p -- "report approved" --> setup["setup-* skill"]
  setup -- "configs, rules" --> admin["fbmcp-admin"]
  setup -- "previews" --> local["fbmcp-w-mcp"]
  query["fbmcp-query"] -- "rows, sums" --> cmp["compare_totals.py"]
  x -- "control totals" --> cmp --> s["setup.json"]
```

The skills hold only what is special about a domain. The method, the schemas and the scripts are shared (`shared/`). `fit.json` names the
fields of the shipped workflows, so it changes when a dashboard needs other fields.

## The local MCP servers

```mermaid
flowchart LR
  client["MCP client"] -- "stdio" --> prog["Program.cs<br/>MCP server; logs to stderr"]
  prog --> tools["Tools/*<br/>list, read, preview, check"]
  tools --> guard["PathGuard.cs<br/>--root folders, --output folder,<br/>links resolved"]
  tools --> engine["*Engine.cs<br/>one shared native context"]
  tools --> section["*Section.cs<br/>own copy of the workflow section model"]
  engine --> loc["LibraryLocation.cs<br/>finds the native library"]
  loc --> lib["libfbme / libfbmp / libfbmdr<br/>through its own C# binding"]
  prog --> cmds["Commands.cs<br/>--version, --check"]
  guard --> fs[("local files")]
```

- **Standalone.** fbme-mcp, fbmp-mcp and fbmdr-mcp each build from their own library's repository only. Each keeps its
  own copy of the workflow section it helps write (`ExtractSection.cs`, `ParseSection.cs`, ...), so none depends on
  fbmcp-w.
- **fbmcp-w-mcp is the exception.** It runs fbmcp-w's own pipeline (`WorkerEngine.cs`), so it needs `fbmcp-w` and all
  three library repositories, and their licenses (`Licenses.cs`).
- **Safe by default.** Reads stay inside the `--root` folders. Only tools given `--output` write, and only below it.

## How a chat answer runs

```mermaid
sequenceDiagram
  autonumber
  participant D as daph
  participant A as fbmcp-assist
  participant A as fbmcp-a
  participant M as Model
  participant Q as fbmcp-query
  participant C as fbmcp-c

  D->>A: POST /v1/chat (token aud fbmcp-assist, conversation, dashboard tiles)
  A->>A: token check (fbmcp-a), exchange for aud fbmcp-mcp
  A->>Q: open MCP connection (this answer only)
  A-->>D: event step
  loop at most Llm:MaxToolRounds
    A->>M: prompt + history + tools
    M-->>A: tool call
    alt data tool
      A->>Q: call tool
      Q->>A: exchange for aud fbmcp-c
      Q->>C: GET /api/v1/...
      C-->>Q: aggregates
      Q-->>A: short result
    else propose_tile
      A->>A: exchange for aud fbmcp-c
      A->>C: POST /api/v1/tiles/check
      C-->>A: spec with defaults, or wrong fields
      A-->>D: event tile (when good)
    end
  end
  M-->>A: final text
  A-->>D: events text, done
  A->>Q: close connection
```

## How an admin change runs

```mermaid
sequenceDiagram
  autonumber
  participant X as MCP client
  participant AD as fbmcp-admin
  participant A as fbmcp-a
  participant C as fbmcp-c
  participant A as fbmcp-assist

  X->>AD: get_workflow (token aud fbmcp-admin)
  AD->>A: token check, exchange for aud fbmcp-c, fbmcp-assist
  AD->>C: GET /api/v1/workflows/{id}
  C-->>AD: config + eTag
  X->>AD: test_workflow_config (sample lines)
  AD->>C: sandbox run, nothing stored
  X->>AD: save_workflow_config (eTag)
  AD->>C: GET /api/v1/workflows/{id}, to work out the changes
  AD-->>X: the changes, to confirm
  X->>AD: save_workflow_config again, with the user's yes
  AD->>C: PUT /api/v1/workflows/{id}/config (If-Match)
  C-->>AD: new revision, or 403 / 412
  X->>AD: set_ai_model
  AD->>AS: PUT /v1/settings
  AS-->>AD: AI mode on (admin role checked by fbmcp-assist)
```

## Rules the code follows

- A caller's token is never forwarded. Each hop gets a new token for its own audience from fbmcp-a, which runs the
  RFC 8693 exchange with Keycloak.
- No service keeps data about users or their questions.
- No project references another project in this repository. Shared ideas (path guards) are copied, not shared, so
  each project builds alone. The services do share fbmcp-a's client library, which is a sibling repository.
- Shared projects name no domain. A domain's words, skills and servers live in `domains/<id>/`.
- Contract tests pin each service to fbmcp-c's `operator.openapi.json`.
