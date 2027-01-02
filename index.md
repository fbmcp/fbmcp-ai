# Documentation Index

Map of all repository documentation in `fbmcp-ai`.

## Root Documents

- [README.md](./README.md) — Repository overview, prerequisites, and build/test commands for all services, MCP servers, and skills.
- [AGENTS.md](./AGENTS.md) — Mandatory documentation, coding, and verification rules for agents working in `fbmcp-ai`.

## Architecture

- [docs/architecture.md](./docs/architecture.md) — Internal architecture of `fbmcp-assist`, the HTTP and stdio MCP servers, domain packs, platform plugins, and release integrity tooling.
- [docs/system-architecture.md](./docs/system-architecture.md) — Integration of `fbmcp-ai` within `fbmcp-suite`, covering ports, Caddy reverse-proxy rules, Docker networks, Keycloak/RFC 8693 token exchange, and inter-service call flows.

## Features and Components

- [docs/features/fbmcp-assist.md](./docs/features/fbmcp-assist.md) — Chat SSE streaming, the OpenAI-compatible model client, model profiles, tile validation, report drafting/summaries, rate limiting, and usage tracking.
- [docs/features/fbmcp-query.md](./docs/features/fbmcp-query.md) — Read-only HTTP MCP server over `fbmcp-c`, domain-scoped `/mcp/{domain}` routing, and complete tool reference.
- [docs/features/fbmcp-admin.md](./docs/features/fbmcp-admin.md) — Admin HTTP MCP server for `fbmcp-c`, `fbmcp-assist` and the AI for guests' texts, including two-step config save confirmation and MCP elicitation.
- [docs/features/fbmcp-houses-mcp.md](./docs/features/fbmcp-houses-mcp.md) — Read-only real-estate HTTP MCP server over `fbmcp-crud` for a signed-in user's properties, bookings, tenancies, maintenance, and finances.
- [docs/features/engine-mcp-servers.md](./docs/features/engine-mcp-servers.md) — Local stdio MCP servers (`fbme-mcp`, `fbmp-mcp`, `fbmdr-mcp`, `fbmcp-w-mcp`), CLI options, path guards, and tool catalogs.
- [docs/features/domain-packs.md](./docs/features/domain-packs.md) — Structure and compilation of the five domain packs (`monitoring`, `schools`, `hotels`, `financial`, `real-estate`) and `.claude-plugin/marketplace.json`.
- [docs/features/platform-skills.md](./docs/features/platform-skills.md) — Platform skill plugins (`fbmcp-admin`, `fbmcp-workflow-authoring`, `fbmcp-onboarding`) and Python helper scripts.
- [docs/features/integrity-and-hardening.md](./docs/features/integrity-and-hardening.md) — Ed25519 startup integrity verification (`StartupIntegrity.cs`), IL obfuscation and method hashing (`IlHardenTool`), and release signing/verification (`harden.mjs`, `verify-dist.mjs`).
