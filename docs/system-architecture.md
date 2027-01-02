# System Architecture (`fbmcp-suite` Integration)

This document describes how `fbmcp-ai` fits into the broader `fbmcp-suite` deployment defined in `fbmcp-docker`.

## 1. Position in `fbmcp-suite`

`fbmcp-suite` separates responsibilities across five layers:
1. **Native C++ engines** (`fbme`, `fbmp`, `fbma`, `fbmq`, `fbmdr`)
2. **Ingestion agent, plugs, and licensing** (`fbmcp-w`, `fbmcp-plugs`, `fbmcp-l`)
3. **Identity, control plane, domain CRUD, and classical ML** (`fbmcp-a`, `fbmcp-c`, `fbmcp-crud`, `fbmcp-ml`)
4. **AI assistant and MCP servers** (`fbmcp-ai`)
5. **Web portal and orchestration** (`daph`, `fbmcp-docker`, `fbm-brand`)

Within Layer 4, `fbmcp-ai` supplies four networked services in `docker-compose.yml` plus four local stdio MCP servers used outside Docker for workflow authoring.

## 2. Deployed Services, Ports, and Docker Networks

| Service | Container Port | Default Host Port | Docker Networks | Upstream Dependencies |
|---|---|---|---|---|
| `fbmcp-query` | `5090` | — | `app`, `edge` | `fbmcp-c:5081`, `fbmcp-a` |
| `fbmcp-assist` | `5100` | — | `app`, `edge` | `fbmcp-query:5090`, `fbmcp-houses-mcp:5140` (optional), `fbmcp-c:5081`, `fbmcp-a`, external/local LLM |
| `fbmcp-admin` | `5110` | `127.0.0.1:5110` (through the proxy) | `app`, `edge` | `fbmcp-c:5081`, `fbmcp-assist:5100`, `fbmcp-crud-real-estate:5130` and `fbmcp-messages:5160` (optional), `fbmcp-a` |
| `fbmcp-houses-mcp` | `5140` | — | `app`, `edge` | `fbmcp-crud-real-estate:5130`, `fbmcp-a` |

All four containers run with `cap_drop: [ALL]`, `no-new-privileges:true`, `read_only: true`, and a `tmpfs` `/tmp`. Only `fbmcp-assist` mounts a volume (`assist_data:/app/data`), from which it takes the settings file of an older version. It keeps the model settings in the key service, and maps `host.docker.internal:host-gateway` so it can reach local LLM servers running on the Docker host.

None of the `fbmcp-ai` services connect to the `data` network or directly to PostgreSQL; all data access goes through `fbmcp-c` or `fbmcp-crud-real-estate`.

## 3. Reverse Proxy Topology (`proxy/Caddyfile`)

Caddy ends the browsers' and programs' TLS and speaks to each service with its own certificate:

| Public URL Env Var | Upstream Target | Request Body Limit | Special Rules |
|---|---|---|---|
| `FBMCP_QUERY_URL` (not in the real-estate cloud) | `fbmcp-query:5090` | `1MB` | — |
| `FBMCP_HOUSES_URL` (not in the real-estate cloud) | `fbmcp-houses-mcp:5140` | `1MB` | — |
| `DAPH_URL`, below `/gateway/assist/` | `fbmcp-gateway`, which passes it to `fbmcp-assist:5100` | `1MB` | Only with the session of a signed-in user, and only paths below `/v1/` |
| `127.0.0.1:5110` | `fbmcp-admin:5110` | `1MB` | Only from the host itself |

`POST /internal/v1/report-summary` on `fbmcp-assist` answers only the certificate of `fbmcp-c`.

## 4. Identity and Token Exchange Flow (`fbmcp-a` + Keycloak)

Every networked `fbmcp-ai` service compiles in `Fbmcp.Auth.Client` from sibling repository `fbmcp-a` and asks `fbmcp-a` (`Auth__ServiceUrl`, port `5120` in the auth stack), which knows it by its certificate (`Service__Certificates`).

1. **Incoming validation**: Each service asks `fbmcp-a` at every request whether the user's token still counts, for its own audience:
   - `fbmcp-assist`: `fbmcp-assist`
   - `fbmcp-query`: `fbmcp-mcp`
   - `fbmcp-houses-mcp`: `fbmcp-mcp`
   - `fbmcp-admin`: `fbmcp-admin` (additionally requires `administration.use`, so only admins get in)
2. **RFC 9728 discovery (MCP servers)**: Unauthenticated requests to `fbmcp-query`, `fbmcp-admin`, or `fbmcp-houses-mcp` receive HTTP `401` with OAuth Protected Resource Metadata pointing clients to `{KEYCLOAK_URL}/realms/fbmcp`. `fbmcp-admin` advertises scopes `openid` and `fbmcp-admin`; `fbmcp-query` and `fbmcp-houses-mcp` advertise `openid`.
3. **RFC 8693 token exchange**: Services never forward a user's incoming token directly to another service. Instead, `IAuthTokenService.ForAudienceAsync` (or `AddFbmcpAuthTokenHandler`) exchanges the user token via `fbmcp-a` for the downstream service's audience:
   - `fbmcp-assist` -> `fbmcp-query` / `fbmcp-houses-mcp` (audience `fbmcp-mcp`)
   - `fbmcp-assist` -> `fbmcp-c` (audience `fbmcp-c`, for `POST /api/v1/tiles/check` and `GET /api/v1/assistant/prompts/{preset}`)
   - `fbmcp-query` -> `fbmcp-c` (audience `fbmcp-c`)
   - `fbmcp-admin` -> `fbmcp-c` (audience `fbmcp-c`), `fbmcp-assist` (audience `fbmcp-assist`), and `fbmcp-crud-real-estate` and `fbmcp-messages` (audience `fbmcp-crud`)
   - `fbmcp-houses-mcp` -> `fbmcp-crud-real-estate` (audience `fbmcp-crud`)

Because every downstream call carries a user-scoped exchanged token, `fbmcp-c`, `fbmcp-crud-real-estate`, and `fbmcp-assist` enforce the signed-in user's roles and row-level ownership on every operation.

## 5. End-to-End Interaction Flows

```mermaid
flowchart LR
    User["daph (Browser)"]
    McpClient["External MCP Client"]
    Caddy["Caddy Proxy (:80/:443)"]
    Auth["fbmcp-a (:5120) + Keycloak"]
    Assist["fbmcp-assist (:5100)"]
    Query["fbmcp-query (:5090)"]
    Admin["fbmcp-admin (:5110)"]
    Houses["fbmcp-houses-mcp (:5140)"]
    Core["fbmcp-c (:5081)"]
    Crud["fbmcp-crud-real-estate (:5130)"]
    Llm["External / Local LLM"]

    User --> Caddy
    McpClient --> Caddy
    Caddy --> GW["fbmcp-gateway (:5170)"] --> Assist
    Caddy --> Query
    Caddy --> Admin
    Caddy --> Houses

    Assist -->|"MCP /mcp or /mcp/{domain} (aud: fbmcp-mcp)"| Query
    Assist -->|"MCP /mcp (aud: fbmcp-mcp)"| Houses
    Assist -->|"tiles/check & prompts (aud: fbmcp-c)"| Core
    Assist -->|"OpenAI-compatible API"| Llm

    Core -->|"POST /internal/v1/report-summary "| Assist
    Query -->|"Operator API /api/v1 (aud: fbmcp-c)"| Core
    Admin -->|"Operator API /api/v1 (aud: fbmcp-c)"| Core
    Admin -->|"Settings /v1/settings (aud: fbmcp-assist)"| Assist
    Houses -->|"Real-Estate CRUD API (aud: fbmcp-crud)"| Crud

    Assist -.->|"Validate & Exchange"| Auth
    Query -.->|"Validate & Exchange"| Auth
    Admin -.->|"Validate & Exchange"| Auth
    Houses -.->|"Validate & Exchange"| Auth
```

### Interactive Chat and Dashboard Proposals (`daph` -> `fbmcp-assist`)
- `daph` sends chat requests to `POST /v1/chat` with `messages`, optional `dashboard` context, `scope` (preset, workspace, workflows, range, filters, entity), and `mode` (`chat`, `outline`, `section`, `rewrite`).
- `fbmcp-assist` streams SSE events back to `daph`. When the model calls `propose_tile`, `fbmcp-assist` validates the spec against `fbmcp-c` (`POST /api/v1/tiles/check`) before sending the `tile` event to `daph`. `daph` fetches the actual chart data from `fbmcp-c`.

### Automatic Report Summaries (`fbmcp-c` -> `fbmcp-assist`)
- When `AutoReports__Enabled=true` on `fbmcp-c`, `fbmcp-c` sends the rendered report facts to `https://fbmcp-assist:5100/internal/v1/report-summary` with its certificate.
- `fbmcp-assist` runs the LLM with `ToolMode = None`, checks every number in the generated summary against the input facts (`NumberCheck`), retries once if an unknown number appears, and returns HTTP `422` if verification still fails.

### External LLM Connectivity
- `fbmcp-assist` asks the model of any OpenAI-compatible HTTP endpoint (`Llm:BaseUrl`; empty: `api.openai.com`). It speaks no other API.
- An admin may enter any server outside of the installation in `daph` or `fbmcp-admin`. An address that leads to a service on the `app` or `edge` network, to the container itself or to a cloud provider's metadata is refused when the connection is made. Only the startup `Llm:BaseUrl` may be inside.
