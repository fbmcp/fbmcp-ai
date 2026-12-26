<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# fbmcp-houses-mcp

The real-estate domain's own MCP server. It reads the signed-in user's own houses from fbmcp-crud's real-estate API:
the houses, their bookings, tenants, platforms, maintenance tasks and ledger, and fbmcp-crud's summaries of them. Read-only.

ASP.NET Core on .NET 10 with the official C# MCP SDK. Streamable HTTP at `/mcp`, port 5140.

## Tools

| Tool | Reads |
|---|---|
| `list_houses` | `GET /api/v1/houses` (`archived` too, on request) |
| `get_house` | `GET /api/v1/houses/{id}` |
| `portfolio_summary` | `GET /api/v1/summary` (`currency`: money is of one currency at a time) |
| `needs_me` | `GET /api/v1/summary`, `/api/v1/tenancies` and `/api/v1/maintenance`, as one short list: waiting guests, double bookings, platform problems, late rents, overdue tasks |
| `house_summary` | `GET /api/v1/houses/{id}/summary` |
| `list_bookings` | `GET /api/v1/houses/{id}/bookings?from&to` |
| `list_tenancies` | `GET /api/v1/tenancies`, or `/api/v1/houses/{id}/tenancies` for one house |
| `platform_status` | `GET /api/v1/houses/{id}/channel` |
| `houses_calendar` | `GET /api/v1/calendar?from&to` (the tool includes the last day) |
| `list_maintenance` | `GET /api/v1/maintenance` (open tasks), or `/api/v1/houses/{id}/maintenance?open` for one house |
| `houses_money` | `GET /api/v1/money?from&to` (the tool includes the last day) |
| `list_ledger` | `GET /api/v1/ledger?from&to`, or `/api/v1/houses/{id}/ledger?from&to` for one house |
| `find_person` | `GET /api/v1/people`; the tool looks for the name itself, so no name is in an address |

Answers are fbmcp-crud's JSON, passed on as they are. Rows of tenants, tasks and entries also carry the house's name and currency, and
tenants of all houses carry only the late rents, the next one and the month up to which all are paid (`lateRents`, `nextRent`, `paidUpTo`), so an answer stays short.

fbmcp-assist, daph's own assistant, uses the same tools for questions about the user's houses. A house of another user is 404 at fbmcp-crud, and "not found"
here.

## Sign-in

- **In.** The same token as fbmcp-query: an MCP client signed in with `fbmcp-mcp-client` (audience `fbmcp-mcp`).
  fbmcp-a checks it. A caller without a token gets a 401 that points at `/.well-known/oauth-protected-resource/mcp`.
- **Out.** Every call to fbmcp-crud carries a token of the same user for the audience `fbmcp-crud`, which fbmcp-a gets
  by token exchange. The realm lets fbmcp-a ask for it (`fbmcp-crud-audience` on the `fbmcp-a` client,
  `fbmcp-docker/keycloak`).

## Build and run

It needs fbmcp-a's client library next to fbmcp-ai (`../fbmcp-a`), like the other services.

```bash
dotnet test fbmcp-houses-mcp.slnx
dotnet run --project src/Fbmcp.Houses     # http://localhost:5140/mcp
```

| Setting | Meaning | Default |
|---|---|---|
| `Crud:BaseUrl` | fbmcp-crud's real-estate API | `http://localhost:5130` |
| `Crud:Audience` | The audience to exchange the token for | `fbmcp-crud` |
| `Auth:ServiceUrl`, `Auth:ServiceSecret` | fbmcp-a, and this service's secret for it | `http://localhost:5120` |
| `Auth:Audience`, `Keycloak:ClientId` | The audience incoming tokens must carry | `fbmcp-mcp` |
| `Keycloak:Authority` | The realm, as MCP clients see it | `http://localhost:8080/realms/fbmcp` |
| `Mcp:PublicUrl` | This endpoint's public URL (the OAuth resource) | `http://localhost:5140/mcp` |

## Add it to Claude Code

The real-estate plugin (`fbmcp-ai/domains/real-estate`) adds it with the market data server. By hand:

```bash
claude mcp add --transport http --client-id fbmcp-mcp-client --callback-port 33418 fbmcp-houses http://localhost:5140/mcp
```

See [docs/architecture.md](docs/architecture.md) for the inside.
