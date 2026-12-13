---
name: fbmcp-deploy
description: Deploy (install, run, upgrade) a released fbmcp solution from the fbmcp-docker release bundle with Docker Compose. Use when asked to deploy, install, run, upgrade or check a released fbmcp version (fbmcp-docker-X.Y.Z-compose.tar.gz), locally or on a server.
---

# Deploying fbmcp from a release

A fbmcp-docker release (`fbmcp/fbmcp-docker`, tag `vX.Y.Z`) runs the whole stack with Docker Compose,
from the release's images. Nothing is built. How the release itself is made: the `fbmcp-release` skill.

The stack has no demo mode, no demo users and no bundled licenses. It always needs real secrets, https URLs,
the reverse proxy, the customer's licenses and real users with a one-time password. Never try to switch a
protection off to make a deploy easier; there is no such switch.

The installation is two deployments. The auth deployment (`docker-compose.auth.yml`) runs on its own host (or the
same one) and serves every app deployment; the app deployments (`docker-compose.yml`) reach it through its public
URLs.

| Auth deployment | What it is | Public URL (`.env`) | Local port |
|---|---|---|---|
| `keycloak` | Sign-in (Keycloak 26.4); `/admin` is blocked at the app proxy | `KEYCLOAK_URL` | 8080 |
| `keycloak-postgres` | Keycloak's database | — | not published |
| `fbmcp-a` | Token checks, token exchange, users and roles (health: `/health`) | `FBMCP_AUTH_URL` | 5120 |

| App deployment | What it is | Public URL (app `.env`) | Local port (127.0.0.1 only) |
|---|---|---|---|
| `proxy` | Caddy: HTTPS, security headers, size limits; the only part on the network, forwards the auth sites | — | 80, 443 |
| `daph` | The portal | `DAPH_URL` | 4200 |
| `fbmcp-c` | The API (health: `/health/ready`) | `FBMCPC_URL` | 5080 |
| `fbmcp-query` | The MCP server for AI agents (`/mcp`) | `FBMCP_QUERY_URL` | 5090 |
| `fbmcp-admin` | The MCP server that configures the portal (`/mcp`) | `FBMCP_ADMIN_URL` | 5110 |
| `fbmcp-assist` | The backend of the portal's AI mode | `FBMCP_ASSIST_URL` | 5100 |
| `keycloak` | Sign-in (Keycloak 26.4); `/admin` is blocked at the proxy | `KEYCLOAK_URL` | 8080 |
| `fbmcp-w` | The bundled agent; runs only with `FBMCP_API_TOKEN` | — | — |
| `postgres` | fbmcp-c's database | — | not published |

One-shot jobs: the app deployment's `preflight` (checks `.env`) and `fbmcpc-db` (fbmcp-c's non-superuser role); the
auth deployment's `preflight` and `keycloak-sync` (applies the realm's security settings, the `fbmcp-a` client and
the roles).

## 0. Before you start

- Requirements: Docker Engine 24+ with Compose v2.24+ (or Docker Desktop), `linux/amd64` or
  `linux/arm64`, at least 4 CPUs and 8 GB of memory (`docker info --format '{{.NCPU}} {{.MemTotal}}'`).
- Ask the user what is needed before starting:
  - **the six license files** the customer was issued (`fbmcp-c.lic`, `daph.lic`, `fbmcp-w.lic`, `fbme.lic`,
    `fbmp.lic`, `fbmdr.lic`). Without a usable fbmcp-c license, fbmcp-c is never ready and nothing behind it
    starts. Never issue licenses here; that is fbmcp-l's job, done by the user;
  - **where it runs**: a server with DNS names (step 4A), or this machine only (step 4B).
- Check the ports are free: `lsof -nP -iTCP:<port> -sTCP:LISTEN` for 80, 443, 4200, 5080, 5090, 5100, 5110 on the
  app host, and 8080 and 5120 on the auth host.
  On the developer's Mac the stack built from source (Compose project `fbmcp-docker`, containers
  `fbmcp-docker-*`) usually holds them. Ask the user before stopping it. Stop it with
  `docker compose -p fbmcp-docker stop` (containers and volumes stay; `docker compose -p fbmcp-docker start`
  brings it back). Never `down -v` it. Other containers of the user that hold a port: change the port in `.env`
  instead, never stop them.
- The Compose project name is the bundle's folder name (for example `fbmcp-docker-200-compose`), so the
  release gets its own volumes and never touches the source stack's data.
- Ask before downloading. The bundle is about 1 MB; each image archive is about 600 MB.

## 1. Download and verify

```bash
mkdir -p ~/fbmcp-deploy && cd ~/fbmcp-deploy
gh release download vX.Y.Z --repo fbmcp/fbmcp-docker --pattern 'fbmcp-docker-X.Y.Z-compose.tar.gz' --pattern 'fbmcp-docker-X.Y.Z-SHA256SUMS.txt'
grep ' fbmcp-docker-X.Y.Z-compose.tar.gz$' fbmcp-docker-X.Y.Z-SHA256SUMS.txt | shasum -a 256 -c
tar -xzf fbmcp-docker-X.Y.Z-compose.tar.gz && cd fbmcp-docker-X.Y.Z-compose
```

The bundle's `README.md` is the install guide and `CONFIGURATION.md` lists every setting. Its `.env.example`
already pins `FBMCP_VERSION=X.Y.Z`. The base images (PostgreSQL, Keycloak, Caddy) are pinned by digest in
`docker-compose.yml`.

## 2. Get the images

Try A first; use B when A fails or the machine cannot reach `ghcr.io`.

### A. From the registry (ghcr.io)

The images are `ghcr.io/fbmcp/{fbmcp-a,fbmcp-c,daph,fbmcp-query,fbmcp-admin,fbmcp-assist,fbmcp-w}:X.Y.Z`.

```bash
docker compose --profile proxy config --images
docker compose --profile proxy pull
docker compose -f docker-compose.auth.yml config --images
docker compose -f docker-compose.auth.yml pull
```

If it fails with `unauthorized` or `denied`, the user signs in once (`docker login ghcr.io`, their GitHub user
name and a token with `read:packages`) and you pull again, or use way B. The user runs `docker login`
themselves. Never ask for, read or type the token.

### B. From the release's image archive (no registry)

1. Pick the archive for the machine: `docker version --format '{{.Server.Arch}}'` gives `arm64` →
   `linux-arm64`, or `amd64` → `linux-x64`.
2. Download it (ask first) and check it against the SHA256SUMS file from step 1:

   ```bash
   gh release download vX.Y.Z --repo fbmcp/fbmcp-docker --pattern 'fbmcp-docker-images-X.Y.Z-linux-arm64.tar.gz'
   grep ' fbmcp-docker-images-X.Y.Z-linux-arm64.tar.gz$' fbmcp-docker-X.Y.Z-SHA256SUMS.txt | shasum -a 256 -c
   ```

   On a machine without internet access, download it elsewhere and copy it over.
3. `docker load -i fbmcp-docker-images-X.Y.Z-linux-arm64.tar.gz`. It holds the six fbmcp images plus
   PostgreSQL, Keycloak and Caddy.
4. Add `--pull never` to every `docker compose up` (step 6).

## 3. Secrets

`cp .env.example .env && chmod 600 .env` for each app deployment, and `cp .env.auth.example .env && chmod 600 .env`
on the auth host. The secrets are empty; `preflight` refuses to start a deployment until each has a new value of the
right length (16+ characters for passwords, 32+ for client secrets and the audit key). Generate them and write them
straight into the right `.env`; never print them. `FBMCP_AUTH_SERVICE_SECRET` must be the same value everywhere.

| Setting | What it is |
|---|---|
| `POSTGRES_PASSWORD` | PostgreSQL's superuser. Only the one-shot `fbmcpc-db` uses it. |
| `FBMCPC_DB_PASSWORD` | fbmcp-c's own database role (`FBMCPC_DB_USER`), not a superuser. |
| `FBMCP_AUDIT_KEY` | Signs the agent's audit trail (app deployment). |
| `KEYCLOAK_ADMIN_PASSWORD` | Keycloak's admin user (auth deployment). |
| `KEYCLOAK_DB_PASSWORD` | Keycloak's own database (auth deployment). |
| `FBMCP_AUTH_CLIENT_SECRET` | The Keycloak client `fbmcp-a`'s secret (auth deployment). |
| `FBMCP_AUTH_SERVICE_SECRET` | What every module sends fbmcp-a on `/internal/v1`. The same in both deployments. |

```bash
python3 - <<'EOF'
import re, secrets
env = open('.env').read()
for k in ['POSTGRES_PASSWORD', 'FBMCPC_DB_PASSWORD', 'FBMCP_AUDIT_KEY', 'FBMCP_AUTH_SERVICE_SECRET']:
    env = re.sub(rf'^{k}=.*$', f'{k}={secrets.token_hex(32)}', env, count=1, flags=re.M)
open('.env', 'w').write(env)
EOF
```

Tell the user the Keycloak admin password is in `.env`; they need it for the first users (step 6).

## 4. URLs

Every public URL must be `https://` and `KEYCLOAK_PROXY_HEADERS=xforwarded`; `preflight` checks both.

### A. On a server

1. One DNS name per service, each pointing at the server; only ports 80 and 443 open in the firewall.
2. In `.env`:

   ```bash
   DAPH_URL=https://portal.example.com
   FBMCPC_URL=https://api.example.com
   KEYCLOAK_URL=https://auth.example.com
   FBMCP_QUERY_URL=https://mcp.example.com
   FBMCP_ADMIN_URL=https://admin-mcp.example.com
   FBMCP_ASSIST_URL=https://assist.example.com
   KEYCLOAK_PROXY_HEADERS=xforwarded
   ```

Caddy gets the certificates from Let's Encrypt. With the customer's own reverse proxy instead: the bundle's
`README.md`, section 6 ("With your own reverse proxy").

### B. On this machine only

Use `.localhost` names. They resolve to 127.0.0.1 without DNS, and Caddy gives them certificates from its own
local CA:

```bash
DAPH_URL=https://portal.localhost
FBMCPC_URL=https://api.localhost
KEYCLOAK_URL=https://auth.localhost
FBMCP_QUERY_URL=https://mcp.localhost
FBMCP_ADMIN_URL=https://admin-mcp.localhost
FBMCP_ASSIST_URL=https://assist.localhost
KEYCLOAK_PROXY_HEADERS=xforwarded
```

The browser warns about the certificate until the user trusts Caddy's root CA
(`docker compose cp proxy:/data/caddy/pki/authorities/local/root.crt .` after the first start, then add it to
the system keychain). Adding it is the user's step; ask, never do it for them.

## 5. Licenses and AI mode

- Copy the customer's six `.lic` files into `licenses/`. Never commit or print them. fbmcp-c's and daph's can
  also be uploaded later in the portal (Settings > Licenses).
- AI mode is off until a model is set: `LLM_PROVIDER`, `LLM_BASE_URL`, `LLM_MODEL` in `.env`, or an admin in the
  portal (Settings > AI model). A model host that is not api.openai.com, api.anthropic.com or `LLM_BASE_URL`'s
  host must be in `LLM_ALLOWED_HOSTS`. The user puts `ANTHROPIC_API_KEY` in `.env` themselves.

## 6. Start and check

Start the auth deployment first, on its host:

```bash
docker compose -p fbmcp-auth -f docker-compose.auth.yml up -d
docker compose -p fbmcp-auth ps             # keycloak and fbmcp-a "healthy"
```

Then every app deployment:

```bash
docker compose --profile proxy up -d       # add --pull never after docker load
docker compose ps                           # every service "healthy"; fbmcp-w has exited (no token yet)
docker compose logs preflight               # only if the stack did not start: says which setting to change
curl -s https://api.localhost/health/ready  # or your FBMCPC_URL; add --cacert root.crt for .localhost
```

What a good first start looks like:

- The auth deployment's `preflight` and `keycloak-sync` exit 0; the app deployment's `preflight` and `fbmcpc-db`
  exit 0.
- `docker compose logs fbmcp-c | grep License` shows each license `Missing -> Valid`.
- One `fail: … Failed executing DbCommand … FROM ef_migrations_history` in fbmcp-c's log on the first start is
  normal: EF Core looks for its migration table before creating it.
- `docker compose logs fbmcp-w` says "The bundled agent is off: FBMCP_API_TOKEN is empty" and exits. That is
  expected until the agent step below.
- `https://<KEYCLOAK_URL>/admin` answers 404: the admin console is never on the network.

### The first users

The realm starts with no users. The user creates them in Keycloak's admin console, reachable only on the
machine itself:

- on a server: `ssh -L 8080:127.0.0.1:8080 <server>`, then http://localhost:8080/admin;
- on this machine: http://localhost:8080/admin (`KEYCLOAK_PORT`).

Keycloak serves the admin console and its sign-in only on http://localhost:`KEYCLOAK_PORT` (`KC_HOSTNAME_ADMIN`
and the master realm's frontend URL, set by `keycloak-sync`), so a tunnel uses the same port on both ends.
In 4.0.0 these are missing and `/admin` redirects to `KEYCLOAK_URL`, where the proxy blocks it: add
`KC_HOSTNAME_ADMIN: http://localhost:${KEYCLOAK_PORT:-8080}` to `keycloak`'s environment in `docker-compose.yml`
and set the master realm's `frontendUrl` to the same address with kcadm.

Sign in as `KEYCLOAK_ADMIN`, open the realm `fbmcp`, add each user, and give them a role of the client
`fbmcp-c`: `viewer`, `operator` or `admin`. At the first sign-in to the portal each user sets a password
(12+ characters) and an authenticator app (one-time password); Keycloak asks for both at every sign-in.
Five wrong passwords lock the account for a while. The user does the sign-ins; never type a user's password.

### The agent

1. The user signs in to the portal (`DAPH_URL`) as an admin, creates the agent under Agents with the id in
   `FBMCP_INSTANCE_ID`, and creates a token.
2. The user puts it in `FBMCP_API_TOKEN` in `.env` (never paste it into chat), then
   `docker compose --profile proxy up -d fbmcp-w`.
3. `docker compose logs fbmcp-w` shows the four component versions and "serving as <FBMCP_INSTANCE_ID>".
   The warning `/data/workflows: no workflow files found` is expected on a fresh install.

Then put any file a workflow reads in `input/` (archives, workbooks, CSV, logs); the agent picks them up within about a minute. Programs and Excel lock files are never read. In most
installations agents run on the machines that hold the archives instead (step 9).

## 7. Upgrade

1. Unpack the new bundle next to the old one on each host. Copy `.env` (set the new `FBMCP_VERSION`), `licenses/`,
   `brand/` and `input/` across.
2. Keep the same Compose project names, or the new folders get new, empty volumes:
   `docker compose -p <old project name> …` for an app stack and `docker compose -p fbmcp-auth …` for the auth
   deployment.
3. Auth host: `docker compose -p fbmcp-auth pull` (or `docker load`), then
   `docker compose -p fbmcp-auth -f docker-compose.auth.yml up -d`; `keycloak-sync` applies the new realm settings.
4. Each app host: `docker compose --profile proxy pull`, then `docker compose --profile proxy up -d`. fbmcp-c
   migrates the database on start.

The data lives in the volumes `<project>_pgdata` (fbmcp-c, app host), `fbmcp-auth_kcdata` (Keycloak's users, auth
host), `<project>_agent_data`, `<project>_assist_data`, `<project>_caddy_data` and `<project>_caddy_config`.

From a release before the security hardening of 2026-12 there is no upgrade path: Keycloak moved to its own
database, the services run as non-root users, and the demo users are gone. Start again from empty volumes, and
ask the user before `down -v` on the old project.

## 8. Stop or remove

- `docker compose --profile proxy stop` / `start`: keeps everything.
- `docker compose --profile proxy down`: removes the containers, keeps the volumes.
- `docker compose --profile proxy down -v` deletes all data, users included. Ask the user first, every time.

## 9. Without Docker

The same release holds every component on its own (`<component>-X.Y.Z-<platform>.tar.gz`, `.zip` on
Windows), for example fbmcp-c as a Windows service or fbmcp-w on a server. Each has a README inside.
