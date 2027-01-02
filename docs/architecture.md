# Internal Architecture (`fbmcp-ai`)

`fbmcp-ai` is organized into five functional layers: the AI assistant web service (`fbmcp-assist`), three deployed HTTP MCP servers, four local stdio MCP servers backed by native C++ engines, domain and platform content packs, and shared integrity/hardening tooling.

## 1. Component Overview

| Component | Type | Runtime / SDK | Transport | Auth / Access |
|---|---|---|---|---|
| `assist/fbmcp-assist` | Web API | .NET 10, ASP.NET Core | HTTP + SSE | `Fbmcp.Auth.Client` (`fbmcp-assist`); `/internal` by certificate |
| `mcp/fbmcp-query` | HTTP MCP server | .NET 10, MCP SDK `2.4.0` | Streamable HTTP | `Fbmcp.Auth.Client` (`fbmcp-mcp`) + RFC 9728 metadata |
| `mcp/fbmcp-admin` | HTTP MCP server | .NET 10, MCP SDK `2.4.0` | Streamable HTTP | `Fbmcp.Auth.Client` (`fbmcp-admin`, `administration.use` permission) + RFC 9728 |
| `domains/real-estate/mcp/fbmcp-houses-mcp` | HTTP MCP server | .NET 10, MCP SDK `2.4.0` | Streamable HTTP | `Fbmcp.Auth.Client` (`fbmcp-mcp`) + RFC 9728 |
| `mcp/fbme-mcp` | Local MCP server | .NET 10 + `libfbme` | stdio | `--root` / `--output` `PathGuard`, `fbme.lic` |
| `mcp/fbmp-mcp` | Local MCP server | .NET 10 + `libfbmp` | stdio | `--root` `PathGuard`, `fbmp.lic` |
| `mcp/fbmdr-mcp` | Local MCP server | .NET 10 + `libfbmdr` | stdio | `--root` / `--output` `PathGuard`, `--allow-http`, `--allow-env`, `fbmdr.lic` |
| `mcp/fbmcp-w-mcp` | Local MCP server | .NET 10 + `fbmcp-w` + native libs | stdio | `--root` / `--workflows` / `--output` `PathGuard`, licenses |

## 2. `fbmcp-assist` Orchestration and Persistence

`assist/fbmcp-assist/src/Fbmcp.Assist` runs as a stateless-per-turn HTTP service with two local JSON persistence files under `data/`.

### Request Pipeline
1. **Startup verification**: `StartupIntegrity.VerifyOnStartup("fbmcp-assist")` runs before `WebApplication.CreateBuilder`.
2. **Authentication and authorization**: `AddFbmcpAuth` validates bearer tokens for audience `fbmcp-assist` via `fbmcp-a`. Admin endpoints (`/v1/settings/*`, `/v1/usage`) require `ai.manage` and `usage.read`, and the chat requires `assistant.use`. `/internal/v1/report-summary` answers only the certificate of `fbmcp-c`. Every networked service names who may call it (`UseServiceCallers`): `fbmcp-assist` the gateway, `fbmcp-admin` and `fbmcp-c`; `fbmcp-query` and `fbmcp-houses-mcp` the proxy and `fbmcp-assist`; `fbmcp-admin` the proxy.
3. **Rate limiting**: `ChatRateLimit` applies a fixed-window limiter (`RateLimit:ChatPerMinute`, default `20`) partitioned by `sub` claim (or remote IP) to `POST /v1/chat`.
4. **Per-turn MCP connection**: `McpQueryTools.OpenAsync` exchanges the user's bearer token via `IAuthTokenService.ForAudienceAsync` for audience `Query:Audience` (default `fbmcp-mcp`), then opens a fresh `McpClient` over Streamable HTTP to either:
   - `Query:HousesMcpUrl` when `scope.preset == "houses"`,
   - `{Query:McpUrl}/{domain}` when `Query:ScopeByDomain` is `true` and `scope.preset` is a known domain, or
   - `Query:McpUrl` otherwise.
   Connections are created per turn and disposed when the turn finishes so user tokens are never shared.
5. **Tool loop and SSE streaming**: `ChatEndpoints.ChatAsync` wraps `IChatClient` in `CountingChatClient` and `FunctionInvokingChatClient` (`MaximumIterationsPerRequest = Llm:MaxToolRounds`, default `6`; `MaximumConsecutiveErrorsPerRequest = 2`). Tool calls emit `step` SSE frames via `StepFunction`, text streams via `text` frames, validated tiles via `tile` frames, report drafts via `outline` and `section` frames, and completion via `done` with token counts.
6. **Domain prompt compilation**: `Fbmcp.Assist.csproj` embeds `domains/*/domain.json` and `domains/*/assistant/**/*` as assembly resources (`domains/<id>/...`). `Verticals` loads them from assembly resources at runtime so the service reads no prompt files from disk. Installation-specific notes are fetched from `fbmcp-c` (`GET /api/v1/assistant/prompts/{preset}`) by `PromptStore` and cached for 1 minute.
7. **Persistence**:
   - `ModelSettings` keeps the settings an admin saves, with the provider's API key, as one value in the key service (`SavedModel`, `Fbmcp.Auth.Keys`). No file and no database holds them. `ModelLoader` reads them after the start and tries again every 5 seconds; until then AI mode is off. `DELETE /v1/settings` cancels active answers via `AnswersToken`, disposes the active `IChatClient`, and saves settings without address, model and key, so AI mode stays off across restarts. A file from an older version (`Llm:SettingsFile`) is moved to the key service at the start, overwritten and deleted. Saved settings whose `provider` is not `openai` are for an API this service does not speak: they are replaced by "off", which deletes their key.
   - `UsageLedger` sets tokens aside in `fbmcp-c` before each answer and settles the real use after it, for the limit of each user's day (`Llm:DailyTokensPerUser`) and the installation's month. Without `fbmcp-c`'s answer no model is asked.

## 3. HTTP MCP Servers (`fbmcp-query`, `fbmcp-admin`, `fbmcp-houses-mcp`)

All three HTTP MCP servers share the same structural pattern:
- Call `StartupIntegrity.VerifyOnStartup(<product>)` at entry.
- Register `AddFbmcpAuth` with `ChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme` and `AddMcp` to publish RFC 9728 OAuth Protected Resource Metadata pointing to Keycloak (`Keycloak:Authority`).
- Register typed `HttpClient` backends with `.AddFbmcpAuthTokenHandler(<target-audience>)`, which exchanges the incoming user JWT via `fbmcp-a` (RFC 8693) on every downstream call.
- Expose `GET /health` and Streamable HTTP MCP endpoints via `app.MapMcp(...)`.

Key differences:
- **`fbmcp-query`** maps both `/mcp` and `/mcp/{domain:fbmcpdomain}` where `DomainScope.Known` is `monitoring`, `schools`, `hotels`, `financial`, `real-estate`. On a domain route, `OperatorClient` restricts workflow visibility to that domain and `OnResourceMetadataRequest` serves per-domain RFC 9728 metadata. All tools are `ReadOnly = true`.
- **`fbmcp-admin`** restricts its `/mcp` endpoint with the permission `administration.use`, which only admins have. It talks to `fbmcp-c` (audience `fbmcp-c`), `fbmcp-assist` (audience `fbmcp-assist`), and for the models that read guests' reviews and messages to `fbmcp-crud-real-estate` and `fbmcp-messages` (audience `fbmcp-crud`). `save_workflow_config` enforces user confirmation using MCP elicitation when supported by the client, or a SHA-256 confirmation code (`ConfigChange.Code`) bound to workflow ID, eTag, and canonicalized JSON otherwise.
- **`fbmcp-houses-mcp`** targets `fbmcp-crud` (`Crud:Audience`, default `fbmcp-crud`) and exposes 13 read-only tools for the signed-in user's own houses.

## 4. Native Engine Stdio MCP Servers

`mcp/fbme-mcp`, `mcp/fbmp-mcp`, `mcp/fbmdr-mcp`, and `mcp/fbmcp-w-mcp` are standalone .NET 10 console hosts using `.WithStdioServerTransport()`.
- All logging is routed to `stderr` (`LogToStandardErrorThreshold = LogLevel.Trace`, minimum level `Warning`) so `stdout` carries only MCP JSON-RPC frames.
- Each server enforces filesystem boundaries at startup and on every tool call via `PathGuard` (`--root` for read directories, `--output` for write directory; write tools stay disabled when `--output` is omitted).
- Each server supports non-MCP CLI modes: `--check`, `--version`, and `--help`.
- Native shared libraries (`libfbme`, `libfbmp`, `libfbmdr`) are built from sibling repositories via `scripts/build-native.sh` and loaded via `LibraryLocation` / P/Invoke.

## 5. Domain Packs and Platform Plugins

`.claude-plugin/marketplace.json` registers 8 plugins (version `4.1.0`):
- **5 domain plugins** under `domains/` (`fbmcp-monitoring`, `fbmcp-hotels`, `fbmcp-real-estate`, `fbmcp-schools`, `fbmcp-financial`), each with `.claude-plugin/plugin.json`, `.mcp.json`, `domain.json`, `assistant/prompt.md` (plus `assistant/houses.md` for `real-estate`), and `skills/*/SKILL.md`.
- **3 platform plugins** under `platform/`:
  - `fbmcp-admin` (connects to `fbmcp-admin` MCP, includes `fbmcp-rule-from-logs` skill)
  - `fbmcp-workflow-authoring` (connects to local stdio MCP servers `fbme-mcp`, `fbmp-mcp`, `fbmdr-mcp`, `fbmcp-w-mcp`)
  - `fbmcp-onboarding` (contains `pains-*`, `xray-*`, and `setup-*` skills per sector, JSON schemas, method docs, and Python profiling/comparison/reporting scripts).

## 6. Startup Integrity and Release Hardening

Every .NET project compiles `shared/StartupIntegrity.cs` directly via `<Compile Include=".../shared/StartupIntegrity.cs" />` and embeds `FbmcpIntegrityEnforce`, `FbmcpIntegrityKeyId`, and `FbmcpIntegrityPublicKeyHex` as `AssemblyMetadata`.

During release packaging (`scripts/harden.mjs`):
1. Debug artifacts (`.pdb`, `.dbg`, `.dSYM`) are stripped.
2. `tools/IlHardenTool --obfuscate` rewrites string literals in `Fbmcp.*` namespaces into an XOR-encoded byte blob with an injected `Fbmcp.Internal._S.D(int, int)` decoder and renames private fields and methods.
3. `tools/IlHardenTool --il-hashes` computes SHA-512 digests of the IL method bodies of `Fbmcp.Integrity.StartupIntegrity::VerifyOnStartup` and `Fbmcp.Integrity.Ed25519Verifier::Verify`.
4. `harden.mjs` hashes all remaining distribution files with SHA-512, signs the `FBMINT1.<payload>.<sig>` manifest using Ed25519, writes `integrity.json`, and `scripts/verify-dist.mjs` validates the package.
