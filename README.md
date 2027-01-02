# fbmcp-ai

`fbmcp-ai` contains the AI assistant service, HTTP and stdio Model Context Protocol (MCP) servers, domain packs, platform skill plugins, and release hardening tools for the `fbmcp` suite.

## What This Repository Contains

- **`assist/fbmcp-assist`** — ASP.NET Core chat and report-summary service (port `5100`) used by `daph` and `fbmcp-c`. Connects to OpenAI-compatible servers, invokes `fbmcp-query` and `fbmcp-houses-mcp` over Streamable HTTP MCP, and validates dashboard tile proposals against `fbmcp-c`.
- **`mcp/fbmcp-query`** — Read-only HTTP MCP server (port `5090`) over `fbmcp-c`'s operator API, with all-domain (`/mcp`) and domain-scoped (`/mcp/{domain}`) endpoints.
- **`mcp/fbmcp-admin`** — Admin HTTP MCP server (port `5110`) for configuring `fbmcp-c` workflows, rules, thresholds, agents, credentials, licenses, monitoring alerts/silences, `fbmcp-assist` AI mode settings, and the models that read guests' reviews and messages.
- **`domains/real-estate/mcp/fbmcp-houses-mcp`** — Read-only HTTP MCP server (port `5140`) over `fbmcp-crud`'s real-estate API for a signed-in user's own properties, bookings, tenancies, maintenance, and ledger.
- **`mcp/fbme-mcp`, `mcp/fbmp-mcp`, `mcp/fbmdr-mcp`, `mcp/fbmcp-w-mcp`** — Local stdio MCP servers wrapping the native `fbme`, `fbmp`, `fbmdr`, and `fbmcp-w` engines for local archive inspection, log parsing, reporting, and workflow authoring.
- **`domains/`** — Five domain packs (`monitoring`, `schools`, `hotels`, `financial`, `real-estate`), each providing `domain.json`, embedded assistant prompts, `.mcp.json`, and domain skills.
- **`platform/`** — Platform plugins (`fbmcp-admin`, `fbmcp-workflow-authoring`, `fbmcp-onboarding`) registered in `.claude-plugin/marketplace.json`, including Python data-profiling and report-rendering scripts.
- **`shared/`, `tools/IlHardenTool`, `scripts/`** — Shared Ed25519 startup integrity verification (`StartupIntegrity.cs`), Mono.Cecil IL obfuscation and method-hash extraction (`IlHardenTool`), and release signing/verification scripts (`harden.mjs`, `verify-dist.mjs`).

## Prerequisites

- **.NET 10 SDK** (`10.0.100`, pinned in each project's `global.json`)
- **Sibling repositories** checked out alongside `fbmcp-ai`:
  - `../fbmcp-a` (`Fbmcp.Auth.Client`, required to build the four HTTP services; override with `-p:FbmcpARoot=<path>`)
  - `../fbmcp-crud` (required for `fbmcp-houses-mcp` OpenAPI contract tests)
  - `../fbme`, `../fbmp`, `../fbmdr`, `../fbmcp-w` (required to build native libraries for the four local stdio MCP servers)
- **Native build toolchain** (only for building native libraries for the stdio MCP servers): CMake, Ninja, C++20 compiler, `pcre2`, `libcurl`, `zlib`
- **Python 3** (standard library for unit tests; optional `matplotlib`, `python-docx`, `reportlab` for report rendering scripts)
- **Node.js** (for `scripts/harden.mjs` and `scripts/verify-dist.mjs`)

## Build and Test Commands

### HTTP Services

```bash
dotnet test mcp/fbmcp-query/fbmcp-query.slnx -c Release
dotnet test mcp/fbmcp-admin/fbmcp-admin.slnx -c Release
dotnet test assist/fbmcp-assist/fbmcp-assist.slnx -c Release
dotnet test domains/real-estate/mcp/fbmcp-houses-mcp/fbmcp-houses-mcp.slnx -c Release
```

### Local Stdio MCP Servers

Build native libraries first (requires sibling `fbme`, `fbmp`, `fbmdr`, `fbmcp-w` repos), then run tests (requires valid licenses via `FBME_LICENSE`, `FBMP_LICENSE`, `FBMDR_LICENSE`, `FBMCP_W_LICENSE`):

```bash
(cd mcp/fbme-mcp && scripts/build-native.sh) && dotnet test mcp/fbme-mcp/fbme-mcp.slnx -c Release
(cd mcp/fbmp-mcp && scripts/build-native.sh) && dotnet test mcp/fbmp-mcp/fbmp-mcp.slnx -c Release
(cd mcp/fbmdr-mcp && scripts/build-native.sh) && dotnet test mcp/fbmdr-mcp/fbmdr-mcp.slnx -c Release
(cd mcp/fbmcp-w-mcp && scripts/build-native.sh) && dotnet test mcp/fbmcp-w-mcp/fbmcp-w-mcp.slnx -c Release
```

### Python Skill Tests

```bash
(cd domains/monitoring/skills/fbmcp-report && python3 -m unittest discover -s tests)
(cd platform/fbmcp-onboarding && python3 -m unittest discover -s tests)
```

## Format and Lint

```bash
scripts/lint.sh                        # check every source file (needs uv)
scripts/lint.sh --fix                  # fix what the tools can fix
git config core.hooksPath .githooks    # once per clone: run the check before every commit
```

## Documentation Index

All architecture guides and per-feature references are indexed in [index.md](./index.md).
