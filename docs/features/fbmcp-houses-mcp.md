# `fbmcp-houses-mcp`

`domains/real-estate/mcp/fbmcp-houses-mcp` (`Fbmcp.Houses`) is a read-only ASP.NET Core Streamable HTTP MCP server listening on port `5140`. It exposes a signed-in user's own houses, bookings, tenancies, platform listings, guests' reviews, maintenance tasks, ledger entries, and what guests should know from `fbmcp-crud`'s real-estate API.

## Endpoints and Authentication

| Route | Auth | Purpose |
|---|---|---|
| `GET /health` | Anonymous | Returns `{ "status": "ok" }`. |
| `/mcp` (from `Mcp:PublicUrl`) | Required (`fbmcp-mcp`) | Streamable HTTP MCP endpoint. |
| `/.well-known/oauth-protected-resource/...` | Anonymous | RFC 9728 metadata pointing to `Keycloak:Authority` with scope `openid`. |

- Incoming tokens are validated by `fbmcp-a` for audience `Keycloak:ClientId` (default `fbmcp-mcp`).
- `CrudClient` uses `.AddFbmcpAuthTokenHandler(Crud:Audience)` (default `fbmcp-crud`) to exchange the user's token via `fbmcp-a` on every call to `Crud:BaseUrl` (`https://fbmcp-crud-real-estate:5130` in Docker).
- `fbmcp-crud` enforces per-user ownership; another user's house ID returns not found.

## Configuration Options

- `Crud:BaseUrl` (default `https://localhost:5130`), `Crud:Audience` (default `fbmcp-crud`), `Crud:Timeout`
- `Keycloak:Authority`, `Keycloak:ClientId` (default `fbmcp-mcp`)
- `Mcp:PublicUrl` (default `http://localhost:5140/mcp`)
- `Auth:ServiceUrl`, `Auth:Audience`
- `Service:Certificates` (required), `Service:Port` (`5140`), `Service:LocalPort` (`5141`)

## MCP Tools (`HouseTools`, All Read-Only, Idempotent)

1. **`list_houses`** (`archived = false`) — Lists the signed-in user's houses with UUIDs, names, addresses, types, and rooms.
2. **`get_house`** (`houseId`) — Returns all fields for a single house.
3. **`portfolio_summary`** (`currency?`) — Returns `fbmcp-crud`'s computed revenue, costs, occupancy, open maintenance, ROI, guest `requests`, `doubleBookings`, and `channelProblem` across houses in one currency (lists other currencies in `currencies`).
4. **`needs_me`** — Aggregates urgent items across all active houses in priority order: guests waiting for an answer, double bookings, dangers in reviews, Airbnb/Booking.com channel problems, overdue rents, overdue maintenance tasks, repeated complaints in reviews, and review replies that wait to be read. The order is the one of daph's Home.
5. **`house_summary`** (`houseId`) — Returns revenue, costs, occupancy, maintenance, ROI, and market value context for one house.
6. **`list_bookings`** (`houseId`, `from?`, `to?`, `page = 1`) — Lists guest bookings for one house, the latest first, flagging `doubleBooked` stays and booking `source`.
7. **`list_tenancies`** (`houseId?`) — Lists tenants and rent schedules for all active houses (compact unpaid summary: `lateRents`, `nextRent`, `paidUpTo`) or full monthly `rents` for one house.
8. **`platform_status`** (`houseId`) — Returns Airbnb and Booking.com connection state via Channex, missing details, last error, and pending guest requests with `answerBy` and `clash`.
9. **`houses_calendar`** (`from`, `to`) — Returns bookings and tenants across all active houses for an inclusive date range (max 100 days; converts inclusive `to` to exclusive `to.AddDays(1)` for the CRUD API).
10. **`list_maintenance`** (`houseId?`, `openOnly = false`, `page = 1`) — Lists open maintenance tasks across all houses, or open/all tasks for one house.
11. **`houses_money`** (`from`, `to`) — Returns income, costs, and net totals per currency, per month, and per house for an inclusive range (max 366 days).
12. **`find_person`** (`name`) — Case- and diacritic-insensitive search (min 2 characters) across guests and tenants in all houses. Returns the first 20 matches as `items`, and `total`.
13. **`list_ledger`** (`houseId?`, `from?`, `to?`, `page = 1`) — Lists individual income and cost ledger entries for one house or all active houses (all-houses query requires `from` and `to`, max 366 days).
14. **`reviews_summary`** (`houseId?`) — Returns the last 12 months of guests' reviews: count, score per platform, praise and complaints per subject, and `problems` that keep coming up.
15. **`list_reviews`** (`houseId?`, `topic?`, `good?`, `urgent = false`, `replyReady = false`, `page = 1`) — Lists reviews, 20 a page, the newest first. `reply` is only the reply's state: the text is left out, and no tool can change or post one.
16. **`good_to_know`** (`houseId`) — Returns all that the owner wrote about one house for guests and tenants: `text`, `question`, `caveat`, `topic` and `audience` (`booked` or `anyone`).

The lists of one house (`list_bookings`, `list_maintenance`, `list_ledger`) return `items` (100 a page) and `total`. The two summaries return at most the first 50 `upcoming` things, and `upcomingTotal` when there are more.

## Contract Verification

`tests/Fbmcp.Houses.Tests/CrudContractTests.cs` verifies `CrudClient` against `fbmcp-crud`'s real-estate OpenAPI document (`../fbmcp-crud/real-estate/docs/api`).
