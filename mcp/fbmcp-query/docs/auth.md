# Sign-in and token exchange

fbmcp-query never uses a token of its own to read data. Every call to fbmcp-c carries a token of the user who asked, so fbmcp-c checks that user's roles.

## The flow

```mermaid
sequenceDiagram
  participant M as MCP client
  participant Q as fbmcp-query
  participant A as fbmcp-a
  participant K as Keycloak
  participant C as fbmcp-c
  M->>Q: POST /mcp (no token)
  Q-->>M: 401, resource_metadata=/.well-known/oauth-protected-resource/mcp
  M->>K: sign in as fbmcp-mcp-client (code + PKCE)
  K-->>M: access token, aud=fbmcp-mcp, with the user's fbmcp-a roles
  M->>Q: POST /mcp, Bearer (aud=fbmcp-mcp)
  Q->>A: token check (aud=fbmcp-mcp)
  A-->>Q: user and roles
  Q->>A: exchange for audience=fbmcp-c
  A->>K: RFC 8693 token exchange (as fbmcp-a)
  K-->>A: access token, aud=fbmcp-c, same user and roles
  A-->>Q: token
  Q->>C: GET /api/v1/..., Bearer (aud=fbmcp-c)
  C-->>Q: data, if the user has the viewer role
```

## The rules

- **fbmcp-query accepts only tokens for itself.** fbmcp-a checks the issuer (the realm), the lifetime and the audience
  `fbmcp-mcp`. A daph token (audience `fbmcp-c`) is refused.
- **It never validates a token itself.** fbmcp-a does, and answers with the user and the roles.
- **It never forwards the caller's token.** It asks fbmcp-a for a token whose audience is `fbmcp-c`, which runs the
  exchange at Keycloak (RFC 8693, standard token exchange). This is what the MCP authorization spec asks for: no
  token passthrough.
- **The MCP client's token is useless at fbmcp-c.** It is not for audience `fbmcp-c`. fbmcp-c answers 401 to it.
- **The exchanged token is the same user.** It carries the user's own fbmcp-a roles, and fbmcp-c's `viewer` policy
  decides what can be read.
- **Exchanged tokens are cached**, in fbmcp-a and in fbmcp-query, until shortly before they expire. Answers are never
  cached.

## Keycloak clients (realm `fbmcp`)

| Client | Kind | Purpose |
|---|---|---|
| `fbmcp-mcp-client` | Public, code flow with PKCE, loopback redirects | MCP clients sign in with it. An audience mapper adds `fbmcp-mcp` |
| `fbmcp-mcp` | Confidential | fbmcp-query itself: the audience its tokens carry |
| `fbmcp-a` | Confidential, service account | fbmcp-a: checks tokens and exchanges them |
| `fbmcp-c` | Bearer-only | fbmcp-c, whose API fbmcp-query reads |

They are defined in `fbmcp-docker/keycloak/fbmcp-realm.json`. Standard token exchange needs Keycloak 26.2 or later; fbmcp-docker runs 26.4. Only fbmcp-a holds a client secret.

## For a real installation

- Replace the `fbmcp-a` secret (`FBMCP_AUTH_CLIENT_SECRET`) and the shared secret (`FBMCP_AUTH_SERVICE_SECRET`).
- Serve fbmcp-query over HTTPS and set `Mcp:PublicUrl` to its public URL.
- Keep fbmcp-a's `Keycloak:RequireHttpsMetadata` true (the default outside Development).
