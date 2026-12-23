<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# fbmcp-query

fbmcp-query is an MCP server that answers questions about what fbmcp found in terminal log archives, for example "errors per terminal last week".
It runs beside [fbmcp-c](../../../fbmcp-c) and reads everything from fbmcp-c's operator API (`/api/v1`), as the signed-in user.
It keeps no data of its own: fbmcp-c stays the only source of truth, and fbmcp-c needs no changes.

```
MCP client ──MCP over HTTP (Keycloak token for fbmcp-mcp)──▶ fbmcp-query ──/api/v1 (exchanged token for fbmcp-c)──▶ fbmcp-c
```

ASP.NET Core on .NET 10 with the official C# MCP SDK. Stateless Streamable HTTP at `/mcp`, and at `/mcp/{domain}` for one domain's workflows only ([docs/domains.md](docs/domains.md)). All tools are read-only.

## Tools

| Tool | Answers | fbmcp-c endpoint |
|---|---|---|
| `workflow_overview` | Which workflows look unusual in the last 24 hours, and why | `/overview` |
| `build_report` | A top-down report of whole days: summary, periods, worst period, issues, worst and best terminals, chart data | `/reports` (plus `/rows/histogram`, `/rules/histogram` with `drill`) |
| `list_workflows` | Which workflow means "errors", "reboots", ...; category names; attention thresholds | `/workflows`, `/workflows/{id}` |
| `count_matches` | Matches per terminal, day or workflow, or a mix | `/summaries/totals` |
| `top_categories` | Most frequent symptoms, exceptions, ... | `/categories` |
| `category_trend` | Category values per day | `/categories/totals` |
| `measure_stats` | A dataset measure per value of a field (average grade per subject, students per school) | `/measures` |
| `measures_as_of` | A dedupe workflow's measure per day as it stood at an earlier time (booking pace) | `/measures/asof` |
| `compare_subjects` | Linked workflows side by side per subject, with stats per group (one student against their school, classroom, everyone) | `/measures/join` |
| `list_rules` | A workflow's rules and the question each one answers | `/rules` |
| `rule_results` | One rule's answer: cases, hours, groups, impact and dates, for every kind of rule | `/rules/results` |
| `rule_totals` | Rule cases per outcome, terminal or day, with p50/p95/p99 | `/rules/totals` |
| `rule_outcomes` | A rule's cases over time, per outcome or terminal | `/rules/histogram` |
| `rule_durations` | A rule's duration percentiles over time | `/rules/durations` |
| `match_timeline` | Matches per time bucket, with peaks | `/rows/histogram` |
| `search_rows`, `get_row` | The matched log lines | `/rows`, `/rows/{id}` |
| `numeric_attributes`, `attribute_series` | Numeric attributes and their trend | `/rows/attrs`, `/rows/series` |
| `list_runs`, `get_run` | Whether the agents ran | `/runs`, `/runs/{id}` |
| `list_agents` | Which agents are online | `/agents` |
| `whoami` | The signed-in user and roles | fbmcp-a `/v1/me` |

Tools that take `workflow` accept several ids separated by commas (a set of workflows), except the rule tools. The row tools take `rule` to read a rule's cases instead of matched lines. Details: [docs/tools.md](docs/tools.md).

## Time ranges

- Ranges are UTC. Every answer repeats the range it used.
- `last_Nd` means the N most recent UTC calendar days, including today. "Last week" is `last_7d`: from 00:00 UTC six days ago until now.
- `last_Nh` is a rolling window of N hours. `today`, `yesterday` and `last_week` also work.
- `from` and `to` (ISO 8601) win over `range`. A date alone covers that whole day.

## Build, test, run

```sh
dotnet build fbmcp-query.slnx
dotnet test fbmcp-query.slnx
dotnet run --project src/Fbmcp.Query     # http://localhost:5090/mcp
```

- `dotnet run` needs the fbmcp stack running (fbmcp-c on `:5080`, fbmcp-a on `:5120`, Keycloak on `:8080`), for example from [fbmcp-docker](../../../fbmcp-docker).
- Put the shared secret in `src/Fbmcp.Query/appsettings.Local.json` (not committed): `{"Auth":{"ServiceSecret":"..."}}`. It is `FBMCP_AUTH_SERVICE_SECRET` in fbmcp-docker's `.env`.
- The contract test checks every call against `fbmcp-c/docs/api/operator.openapi.json` in the sibling repository (or in `$FBMCP_SRC`).
- In Docker, fbmcp-docker runs it as the `fbmcp-query` service on port 5090.

## Settings

| Setting | Meaning | Default |
|---|---|---|
| `FbmcpC:BaseUrl` | fbmcp-c's address | `http://localhost:5080` |
| `Auth:ServiceUrl`, `Auth:ServiceSecret` | fbmcp-a's address and the shared secret (`FBMCP_AUTH_SERVICE_SECRET`) | required |
| `Auth:Audience` | The audience of this server's tokens | `fbmcp-mcp` |
| `Keycloak:Authority` | The realm, as MCP clients see it (the sign-in address in the metadata) | `http://localhost:8080/realms/fbmcp` |
| `Keycloak:ClientId` | This server's client id: the audience it accepts | `fbmcp-mcp` |
| `Mcp:PublicUrl` | The MCP endpoint's public URL (the OAuth resource) | `http://localhost:5090/mcp` |
| `Mcp:PortalUrl` | daph's URL, for links in answers. Empty: no links | `http://localhost:4200` |

## Connecting an MCP client

1. Add the server as a remote (HTTP) MCP server: `http://localhost:5090/mcp`.
2. The client gets a 401 that points to `/.well-known/oauth-protected-resource/mcp`, which names Keycloak as the authorization server.
3. Sign in with the public client **`fbmcp-mcp-client`** (authorization code with PKCE, loopback redirect). The realm has no dynamic client registration, so the client must let you set a client id.
4. Any user with the `viewer` role can ask questions.

## Documentation

- [docs/agent-install.md](docs/agent-install.md): step-by-step install and connect instructions for AI agents, with a check after each step.
- [docs/architecture.md](docs/architecture.md): where fbmcp-query fits, and how a question becomes an fbmcp-c call.
- [docs/auth.md](docs/auth.md): sign-in, token exchange, and the Keycloak clients.
- [docs/tools.md](docs/tools.md): each tool, its arguments and its limits.
