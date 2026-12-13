<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# fbmcp-houses-mcp architecture

One ASP.NET Core project, `src/Fbmcp.Houses`, with its tests in `tests/Fbmcp.Houses.Tests`. It references no other
project in fbmcp-ai; it compiles fbmcp-a's client library (`../fbmcp-a`) and fbmcp-ai's `shared/StartupIntegrity.cs`,
like the other services.

```mermaid
flowchart LR
  client["MCP client<br/>(Claude, IDEs, agents)"]
  kc["Keycloak"]
  a["fbmcp-a<br/>token checks, exchanges"]
  crud["fbmcp-crud real-estate API<br/>/api/v1 (houses, bookings,<br/>maintenance, ledger, summary)"]

  subgraph houses["fbmcp-houses-mcp :5140"]
    prog["Program.cs<br/>MCP server at /mcp,<br/>fbmcp-a token check (aud fbmcp-mcp)"]
    tools["Tools/HouseTools.cs<br/>7 read-only tools,<br/>argument checks"]
    api["Api/CrudClient.cs<br/>GET only, JSON passed on"]
    prog --> tools --> api
  end

  client -- "MCP (token aud fbmcp-mcp)" --> prog
  api -- "GET /api/v1 (token aud fbmcp-crud)" --> crud
  prog -. "token check" .-> a
  api -. "exchange for fbmcp-crud" .-> a
  a -. "JWKS, token exchange" .-> kc
  client -. "sign-in (fbmcp-mcp-client)" .-> kc
```

## How a call runs

```mermaid
sequenceDiagram
  autonumber
  participant X as MCP client
  participant H as fbmcp-houses-mcp
  participant A as fbmcp-a
  participant R as fbmcp-crud

  X->>H: tools/call house_summary (token aud fbmcp-mcp)
  H->>A: check the token
  A-->>H: the user
  H->>H: house id is a UUID? else the model gets the reason
  H->>A: exchange for aud fbmcp-crud
  H->>R: GET /api/v1/houses/{id}/summary
  R-->>H: the summary, or 404 when the house is not the user's
  H-->>X: the summary as JSON, or "not found"
```

## Rules

- **Read-only.** Every tool is a GET. Changes happen in daph's My houses screens.
- **The user's own houses only.** fbmcp-crud decides that from the exchanged token (`OwnerId` is the Keycloak
  subject); this server never sees another user's data.
- **fbmcp-crud's numbers.** The summaries are passed on unchanged; the tools never compute.
- **Pinned to fbmcp-crud.** `CrudContractTests` checks every call against
  `fbmcp-crud/real-estate/docs/api/real-estate.openapi.json`.
