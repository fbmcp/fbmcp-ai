# Architecture

## Where fbmcp-query fits

fbmcp-query is a sidecar of fbmcp-c. It is another reader of fbmcp-c's operator API, like the daph portal.

```mermaid
flowchart LR
  A[MCP client] -- "MCP, Streamable HTTP (token for fbmcp-mcp)" --> Q[fbmcp-query]
  Q -- "token check, exchange" --> A[fbmcp-a]
  A -- "token exchange" --> K[Keycloak]
  Q -- "GET /api/v1/... (token for fbmcp-c)" --> C[fbmcp-c]
  D[daph] -- "/api/v1 (token for fbmcp-c)" --> C
  C --> P[(PostgreSQL)]
  W[fbmcp-w agents] -- "agent and ingest APIs" --> C
```

- **No data of its own.** fbmcp-query has no database and caches no answers. Every answer is read from fbmcp-c at the time of the question.
- **Nothing fbmcp-c does not serve.** It reads the operator API daph reads, plus `/reports`, which exists for report writers like this server. fbmcp-c still decides who may read what.
- **Read-only.** Every tool is a GET. No tool starts work, changes configs or manages agents.
- **Stateless.** No MCP sessions, so it can run as several copies behind a load balancer.

## One question, end to end

"Errors per terminal last week":

1. The model calls `list_workflows` and picks `errors` from the descriptions.
2. The model calls `count_matches` with `workflow=errors`, `range=last_week`.
3. `TimeRange.Resolve` turns `last_week` into `[00:00 UTC six days ago, now)` (`src/Fbmcp.Query/TimeRange.cs`).
4. `OperatorClient.SummaryTotalsAsync` asks fbmcp-c for `GET /api/v1/summaries/totals?workflow=errors&from=...&to=...&by=terminal` (`src/Fbmcp.Query/Api/OperatorClient.cs`).
5. `ExchangedTokenHandler` puts an fbmcp-c token on the call ([auth.md](auth.md)).
6. fbmcp-c adds up the summaries in PostgreSQL and returns one row per terminal.
7. `SummaryTools.CountMatches` sorts by count, keeps the top `limit`, adds the total, the resolved range, a note on how counts work, and a link to the same view in daph (`src/Fbmcp.Query/Tools/SummaryTools.cs`).
8. If nothing matched, it also says which days the stored data covers, so "none last week" is not read as "no data".

## Code

| Path | What it does |
|---|---|
| `Program.cs` | Hosting, sign-in, the MCP server and its tools |
| `QueryOptions.cs` | Settings |
| `TimeRange.cs` | Relative and absolute time ranges, in UTC |
| fbmcp-a's client library | Token checks, exchanges (cached per caller token until shortly before it expires) and the current user |
| `Auth/ExchangedTokenHandler.cs` | Adds the exchanged token to every fbmcp-c call |
| `Api/OperatorClient.cs`, `Api/OperatorDtos.cs` | The read-only part of fbmcp-c's operator API |
| `Tools/OverviewTools.cs` | Which workflows look unusual in the last 24 hours, with daph's attention rules |
| `Tools/ReportTools.cs` | A date-range report from fbmcp-c's `/reports`, whole UTC days, links, and the worst day hour by hour on request |
| `Tools/SummaryTools.cs` | Pre-counted answers: workflows, counts, categories, dataset measures |
| `Tools/RowTools.cs` | Answers from the matched rows: timeline, rows, numeric attributes |
| `Tools/RuleTools.cs` | Business rules: the rules, their outcomes and durations |
| `Tools/SystemTools.cs` | Runs, agents, the signed-in user |
| `Tools/PortalLinks.cs` | Links to the same view in daph, and the workspace each workflow is in |
| `Tools/ToolSupport.cs` | Error messages for the model, shortening |

## Keeping answers small

A model reads every answer, so the tools return summaries, not data dumps:

- Counts come from summaries, category and measure tables, which fbmcp-w and fbmcp-c have already added up.
- Lists are capped (`limit`, `max`, `buckets`) and say when they were cut.
- Raw log lines and long attribute values are shortened in lists. `get_row` returns one line in full.
- A run result larger than 20,000 characters is left out.

## Errors

Tools turn the errors a user can act on into messages the model sees (`ToolSupport.Run`): bad arguments, fbmcp-c's validation errors, a missing role (403), an unknown id (404), and a refused token exchange or an unreachable fbmcp-a. Tokens never appear in messages.

## Contract with fbmcp-c

`tests/Fbmcp.Query.Tests/OperatorContractTests.cs` calls every `OperatorClient` method and checks each request against `fbmcp-c/docs/api/operator.openapi.json`: the path, GET, and each query parameter. When fbmcp-c changes its API in a way that breaks this server, that test fails.
