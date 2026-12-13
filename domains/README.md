<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# Domains

fbmcp serves five domains. Each folder here holds everything AI needs for one domain, and is a Claude Code plugin:

| Domain | Plugin | MCP servers | Skills |
|---|---|---|---|
| [monitoring](monitoring) | `fbmcp-monitoring` | `fbmcp-monitoring` (fbmcp-query, `/mcp/monitoring`) | `fbmcp-report` |
| [hotels](hotels) | `fbmcp-hotels` | `fbmcp-hotels` (fbmcp-query, `/mcp/hotels`) | `fbmcp-hotel-kpis` |
| [real-estate](real-estate) | `fbmcp-real-estate` | `fbmcp-real-estate` (fbmcp-query, `/mcp/real-estate`), `fbmcp-houses` ([fbmcp-houses-mcp](real-estate/mcp/fbmcp-houses-mcp)) | `fbmcp-property-market`, `fbmcp-my-houses` |
| [schools](schools) | `fbmcp-schools` | `fbmcp-schools` (fbmcp-query, `/mcp/schools`) | `fbmcp-school-insights` |
| [financial](financial) | `fbmcp-financial` | `fbmcp-financial` (fbmcp-query, `/mcp/financial`) | `fbmcp-market-movers` |

The parts every domain shares stay outside, and know no domain: fbmcp-query, fbmcp-admin, fbmcp-assist and the local
workflow servers (`../mcp`, `../assist`). [platform](../platform) holds the plugins for them that are not about one
domain.

## What a domain folder holds

```
<domain>/
  domain.json               id, title, order, description, the chat's starter questions
  assistant/prompt.md       what the chat (fbmcp-assist) is told about this domain
  skills/<skill>/SKILL.md   the domain's Claude Code skills
  mcp/<server>/             the domain's own MCP servers, when it has its own backend (real-estate only, for now)
  .mcp.json                 the plugin's MCP servers
  .claude-plugin/plugin.json
```

- **The id is the domain's name everywhere.** It is fbmcp-c's `preset` of a workflow, daph's dashboard preset,
  fbmcp-query's `/mcp/{domain}` and fbmcp-assist's vertical. Do not rename one.
- **The chat's words live here.** fbmcp-assist compiles `domain.json` and `assistant/` in as resources
  (`assist/fbmcp-assist/docs/verticals-and-profiles.md`). Edit them here, then rebuild fbmcp-assist.
- **One domain, one endpoint.** Each plugin reads data through fbmcp-query's endpoint for its domain, so it sees only
  that domain's workflows (`../mcp/fbmcp-query/docs/domains.md`). The tools and the sign-in are the same for all.
- **No shared code.** A domain's MCP server builds alone, like every project in fbmcp-ai.

## Install a plugin

The repository is a plugin marketplace (`../.claude-plugin/marketplace.json`). In Claude Code:

```bash
claude plugin marketplace add /path/to/fbmcp-ai
```

```bash
claude plugin install fbmcp-hotels@fbmcp
```

The MCP servers sign in at Keycloak with the public client `fbmcp-mcp-client` the first time they connect. Where they
are comes from environment variables, with local defaults. They are the same values as an installation's
(fbmcp-docker `.env`): the address without `/mcp`.

| Variable | Default | Used by |
|---|---|---|
| `FBMCP_QUERY_URL` | `http://localhost:5090` | every domain plugin (`/mcp/<domain>` is added) |
| `FBMCP_HOUSES_URL` | `http://localhost:5140` | `fbmcp-real-estate` (`/mcp` is added) |

## Add a domain

1. Pick the id. Add it to fbmcp-c's `Presets` (`Fbmcp.Api.Core/Configs/Presets.cs`), fbmcp-query's
   `DomainScope.Known` and daph's presets.
2. Copy a domain folder. Write `domain.json`, `assistant/prompt.md` and at least one skill.
3. Add the plugin to `../.claude-plugin/marketplace.json`, and run `claude plugin validate` on the folder and on the
   repository.
4. Rebuild fbmcp-assist; its test checks that every domain pack is compiled in.
