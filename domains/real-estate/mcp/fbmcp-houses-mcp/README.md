<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# fbmcp-houses-mcp

The real-estate domain's own MCP server. It reads the signed-in user's own houses from fbmcp-crud's real-estate API:
the houses, their bookings, maintenance tasks and ledger, and fbmcp-crud's summaries of them. Read-only.

ASP.NET Core on .NET 10 with the official C# MCP SDK. Streamable HTTP at `/mcp`, port 5140.

## Tools

| Tool | Reads |
|---|---|
| `list_houses` | `GET /api/v1/houses` (`archived` too, on request) |
| `get_house` | `GET /api/v1/houses/{id}` |
| `portfolio_summary` | `GET /api/v1/summary` |
| `house_summary` | `GET /api/v1/houses/{id}/summary` |
| `list_bookings` | `GET /api/v1/houses/{id}/bookings?from&to` |
| `list_maintenance` | `GET /api/v1/houses/{id}/maintenance?open` |
| `list_ledger` | `GET /api/v1/houses/{id}/ledger?from&to` |

Answers are fbmcp-crud's JSON, passed on as they are. A house of another user is 404 at fbmcp-crud, and "not found"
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
