# Sign-in and token exchange

fbmcp-query never uses a token of its own to read data. Every call to fbmcp-c carries a token of the user who asked, so fbmcp-c checks that user's roles.

## The flow

```mermaid
sequenceDiagram
  participant M as MCP client
  participant Q as fbmcp-query
  participant K as Keycloak
  participant C as fbmcp-c
  M->>Q: POST /mcp (no token)
  Q-->>M: 401, resource_metadata=/.well-known/oauth-protected-resource/mcp
  M->>K: sign in as fbmcp-mcp-client (code + PKCE)
  K-->>M: access token, aud=fbmcp-mcp
  M->>Q: POST /mcp, Bearer (aud=fbmcp-mcp)
  Q->>K: token exchange as fbmcp-mcp, audience=fbmcp-c
  K-->>Q: access token, aud=fbmcp-c, same user and roles
  Q->>C: GET /api/v1/..., Bearer (aud=fbmcp-c)
  C-->>Q: data, if the user has the viewer role
```

## The rules

- **fbmcp-query accepts only tokens for itself.** It checks the issuer (the realm) and the audience `fbmcp-mcp`. A daph token (audience `fbmcp-c`) gets a 401.
- **It never forwards the caller's token.** It exchanges it at Keycloak (RFC 8693, standard token exchange) for a token whose audience is `fbmcp-c`. This is what the MCP authorization spec asks for: no token passthrough.
- **The MCP client's token is useless at fbmcp-c.** `fbmcp-mcp-client` has `fullScopeAllowed: false`, so its tokens carry no fbmcp-c roles and are not for audience `fbmcp-c`. fbmcp-c answers 401 to them.
- **The exchanged token is the same user.** It carries the user's own fbmcp-c roles (`resource_access.fbmcp-c.roles`). fbmcp-c's `viewer` policy decides what can be read.
- **Exchanged tokens are cached in memory**, keyed by a SHA-256 of the caller's token, until 30 seconds before they expire. Answers are never cached.

## Keycloak clients (realm `fbmcp`)

| Client | Kind | Purpose |
|---|---|---|
| `fbmcp-mcp-client` | Public, code flow with PKCE, loopback redirects | MCP clients sign in with it. An audience mapper adds `fbmcp-mcp` |
| `fbmcp-mcp` | Confidential, `standard.token.exchange.enabled` | fbmcp-query itself. An audience mapper adds `fbmcp-c`, the audience it may exchange for |
| `fbmcp-c` | Bearer-only | fbmcp-c, unchanged |

They are defined in `fbmcp-docker/keycloak/fbmcp-realm.json`. Standard token exchange needs Keycloak 26.2 or later; fbmcp-docker runs 26.4.

## For a real installation

- Replace the `fbmcp-mcp` secret (`fbmcp-mcp-dev-secret-change-me`) in Keycloak and in `Keycloak:ClientSecret`.
- Turn off `directAccessGrantsEnabled` on `fbmcp-mcp-client`. The demo realm enables it so tests can get a token with a password.
- Serve fbmcp-query over HTTPS and set `Mcp:PublicUrl` to its public URL.
- Keep `Keycloak:RequireHttpsMetadata` true (the default outside Development).
