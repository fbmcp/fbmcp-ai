# Installing fbmcp-query: instructions for agents

This guide is for AI agents (Claude Code, Cursor, Gemini CLI and others) asked to install or connect the fbmcp-query MCP server.
Follow the steps in order. Each step has a check. Do not go to the next step until the check passes.

## What you are installing

- fbmcp-query is a remote MCP server. It speaks Streamable HTTP at `http://localhost:5090/mcp`.
- For one domain only, use `http://localhost:5090/mcp/<domain>` (`monitoring`, `hotels`, `real-estate`, `schools`, `financial`). Everything below works the same; see [domains.md](domains.md).
- It is read-only. It answers questions about fbmcp's findings (for example "errors per terminal last week") by reading fbmcp-c.
- It needs a signed-in user. Sign-in is OAuth with Keycloak, using the pre-registered public client **`fbmcp-mcp-client`**.
- Keycloak does not allow dynamic client registration in this realm. **You must give the MCP client the client id `fbmcp-mcp-client`.** A client that cannot take a client id cannot connect.

## Rules for agents

- **Never type a user's password.** The user signs in themselves in the browser window the MCP client opens.
- **Do not change** `fbmcp-docker/keycloak/fbmcp-realm.json`, the client secret, or Keycloak settings unless the user asks. Ask before turning on dynamic client registration; it lets any local program create clients in the realm.
- **Do not commit** `appsettings.Local.json` or any file with a secret.
- **Restarting Keycloak signs everyone out** of daph and the MCP server. Tell the user before you restart it.

## Step 1: Check the repositories

The repositories must be siblings in one folder:

```text
<parent>/
  fbmcp-c/  fbmcp-w/  daph/  fbme/  fbmp/  fbmdr/
  fbmcp-ai/  fbmcp-docker/
```

**Check:**

```bash
ls ../../../fbmcp-docker/docker-compose.yml ../../../fbmcp-c/docs/api/operator.openapi.json
```

Run it from `fbmcp-ai/mcp/fbmcp-query`. Both files must exist. If not, ask the user where the repositories are.

## Step 2: Start the server

### Option A (recommended): the Docker stack

```bash
cd <parent>/fbmcp-docker && docker compose up -d --build
```

This starts PostgreSQL, Keycloak 26.4, fbmcp-c, daph, fbmcp-w and fbmcp-query. The first build takes several minutes; run it in the background.

If the stack was already running before fbmcp-query existed, start only what changed:

```bash
cd <parent>/fbmcp-docker && docker compose up -d --build keycloak fbmcp-query
```

### Option B: run from source (fbmcp-c and Keycloak already running)

1. Create `src/Fbmcp.Query/appsettings.Local.json` (it is git-ignored):

   ```json
   { "Keycloak": { "ClientSecret": "<the fbmcp-mcp client's secret>" } }
   ```

   Ask the user for the shared secret fbmcp-a's clients use (`FBMCP_AUTH_SERVICE_SECRET` in fbmcp-docker's `.env`). Never guess it.
2. Start it from `fbmcp-ai/mcp/fbmcp-query`:

   ```bash
   dotnet run --project src/Fbmcp.Query
   ```

   It listens on `http://localhost:5090` in the Development environment.

**Check (both options):**

```bash
curl -fsS http://localhost:5090/health
```

Expected: `{"status":"ok"}`.

## Step 3: Check sign-in and the tools

1. An anonymous call must be refused, with a pointer to the sign-in metadata:

   ```bash
   curl -s -o /dev/null -D - -X POST http://localhost:5090/mcp -H "Content-Type: application/json" -d '{}' | grep -iE "^HTTP|www-authenticate"
   ```

   Expected: `401` and `WWW-Authenticate: Bearer resource_metadata="http://localhost:5090/.well-known/oauth-protected-resource/mcp"`.

2. The metadata must name Keycloak:

   ```bash
   curl -s http://localhost:5090/.well-known/oauth-protected-resource/mcp
   ```

   Expected: `"authorization_servers":["http://localhost:8080/realms/fbmcp"]`.

3. Ask the user to connect the MCP client and sign in, in the browser window it opens, then call `whoami`. No client
   accepts a password grant for fbmcp-query, so there is no curl shortcut.

   Expected: `whoami` names the user and their roles; the client lists 13 tools, from `list_workflows` to `whoami`.

## Step 4: Register the server in the MCP client

### Claude Code

```bash
claude mcp add --transport http --client-id fbmcp-mcp-client --callback-port 33418 fbmcp-query http://localhost:5090/mcp
```

- Add `--scope project` to write it to `.mcp.json` for everyone in the project, or `--scope user` for all your projects. The default is this project, for you only.
- `--callback-port` fixes the port of the sign-in redirect. Any free port works: the realm accepts `http://localhost:<any port>`.
- No client secret: `fbmcp-mcp-client` is a public client. Do not pass `--client-secret`.

The resulting `.mcp.json` entry, if you prefer to write it by hand:

```json
{
  "mcpServers": {
    "fbmcp-query": {
      "type": "http",
      "url": "http://localhost:5090/mcp",
      "oauth": {
        "clientId": "fbmcp-mcp-client",
        "callbackPort": 33418
      }
    }
  }
}
```

### MCP Inspector

Run `npx @modelcontextprotocol/inspector`. Choose transport Streamable HTTP and URL `http://localhost:5090/mcp`. In the authentication settings, set the client id to `fbmcp-mcp-client`, leave the secret empty, and start the OAuth flow.

### Other MCP clients

Use these values:

| Setting | Value |
|---|---|
| Transport | Streamable HTTP |
| URL | `http://localhost:5090/mcp` |
| OAuth client id | `fbmcp-mcp-client` |
| OAuth client secret | none (public client, PKCE) |
| Redirect URI | any `http://localhost:<port>/...` or `http://127.0.0.1:<port>/...` |
| Scope | `openid` |

If the client has no way to set a client id, stop and tell the user. It would need dynamic client registration, which this realm does not allow.

## Step 5: The user signs in

The first time the client uses the server, it opens a Keycloak sign-in page in the browser. **The user signs in, not you.** Any user needs the `viewer` role in fbmcp-c.

In Claude Code, the user can start the sign-in with `/mcp`, then choose `fbmcp-query` and authenticate.

**Check:** ask the client to call `whoami`. Expected: the user's name and roles, for example `{"name":"viewer","roles":["viewer"]}`.

## Step 6: Try a question

Ask: "Which workflows are there?" (`list_workflows`), then "Errors per terminal last week" (`count_matches`).

If last week has no data, the answer says which dates are stored in `storedData`. Ask about that period to see counts.

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| `curl: (7) Failed to connect` on port 5090 | fbmcp-query is not running. Check `docker compose ps fbmcp-query` or the `dotnet run` output. |
| Container exits at start with `Auth:ServiceSecret is required` | Set `FBMCP_AUTH_SERVICE_SECRET` (Docker) or `appsettings.Local.json` (source). |
| Sign-in page says `Invalid parameter: redirect_uri` | The client's redirect is not a loopback address. Use `http://localhost:<port>` or `http://127.0.0.1:<port>`. |
| Client error about client registration | The client tried dynamic registration. Give it the client id `fbmcp-mcp-client`. |
| Tool error `fbmcp-a refused a token for fbmcp-c ...` | The token was not issued by `fbmcp-mcp-client`, or fbmcp-a is not running. Sign in again through that client. |
| Tool error `Keycloak refused to exchange ... unsupported_grant_type` or similar | Keycloak is older than 26.2. The compose file pins 26.4; recreate the container: `docker compose up -d keycloak`. |
| Tool error `the signed-in user lacks the role fbmcp-c needs for this (viewer) (403)` | Give the user the `viewer` client role of `fbmcp-c` in Keycloak. |
| Tool error `fbmcp-a refused the token` right after Keycloak restarted | fbmcp-a still holds the old signing keys. Wait a few seconds and retry; it refreshes them by itself. |
| Tool error `fbmcp-c is not ready (503)` | fbmcp-c is starting or its license is not usable. Check `curl http://localhost:5080/health/ready`. |
| `HTTPS required` errors at start (source run) | Run in Development (`dotnet run` does), or set `Keycloak:RequireHttpsMetadata` to `false` for a local http Keycloak. |

## Removing it

```bash
claude mcp remove fbmcp-query
```

```bash
cd <parent>/fbmcp-docker && docker compose stop fbmcp-query
```
