# fbmcp-ai

AI access to the fbmcp system, per domain: monitoring, hotels, real-estate, schools and financial.

## Domains (`domains/`)

Each domain is one folder and one Claude Code plugin: its MCP servers, its skills, and what daph's chat is told about
it. See [domains/README.md](domains/README.md).

| Plugin | What it gives | MCP servers |
|---|---|---|
| [fbmcp-monitoring](domains/monitoring) | Monitoring data and the `fbmcp-report` skill (Word/PDF reports) | fbmcp-query `/mcp/monitoring` |
| [fbmcp-hotels](domains/hotels) | Hotel KPIs (occupancy, ADR, RevPAR, GOP) | fbmcp-query `/mcp/hotels` |
| [fbmcp-real-estate](domains/real-estate) | The property market, and a user's own houses, bookings, maintenance and money | fbmcp-query `/mcp/real-estate`, [fbmcp-houses-mcp](domains/real-estate/mcp/fbmcp-houses-mcp) |
| [fbmcp-schools](domains/schools) | Grades, attendance and enrollment | fbmcp-query `/mcp/schools` |
| [fbmcp-financial](domains/financial) | Market prices and movers | fbmcp-query `/mcp/financial` |

The parts below are shared and know no domain. The [platform](platform) plugins wrap the shared MCP servers that are
not about one domain (`fbmcp-admin`, `fbmcp-workflow-authoring`), and hold the skills for bringing in a new client
([fbmcp-onboarding](platform/fbmcp-onboarding)). The repository is a plugin marketplace:

```bash
claude plugin marketplace add /path/to/fbmcp-ai
```

```bash
claude plugin install fbmcp-hotels@fbmcp
```

## MCP servers (`mcp/`)

| Server | What it answers | Runs beside |
|---|---|---|
| [fbmcp-query](mcp/fbmcp-query) | Questions about what fbmcp found, for example "errors per terminal last week", and top-down reports of a date range. Read-only, as the signed-in user. `/mcp` sees every domain; `/mcp/{domain}` only that domain's workflows. | fbmcp-c |
| [fbmcp-admin](mcp/fbmcp-admin) | Configuring the portal: workflow configs and their rules (tried in the sandbox first), attention thresholds, agents and credentials, licenses, and daph's AI mode (on or off, and its model). Enough on its own to make a rule from pasted log lines. As the signed-in user; fbmcp-c and fbmcp-assist check the roles. | fbmcp-c and fbmcp-assist |
| [fbme-mcp](mcp/fbme-mcp) | Listing, reading and extracting files in ZIP and CAB archives (also nested), to look into log archives or to write a workflow's `extract` section. Local (stdio); writes only with `--output`. | The agent's own machine |
| [fbmp-mcp](mcp/fbmp-mcp) | Trying fbmp parsers and filters on local log files, to write a workflow's `parse` section or to count what is in the logs. Read-only, local (stdio). | The agent's own machine |
| [fbmdr-mcp](mcp/fbmdr-mcp) | Checking and previewing fbmdr configs on local JSON and NDJSON, to write a workflow's `report` section, and writing CSV, JSON, Excel or SQLite reports. Local (stdio); writes only with `--output`. | The agent's own machine |
| [fbmcp-w-mcp](mcp/fbmcp-w-mcp) | Writing and checking whole fbmcp-w workflows, previewing the rows, terminals and summary they give on local archives, and running them into report files. Local (stdio); writes only with `--output`. | The agent's own machine |

## daph AI mode (`assist/`)

| Service | What it does | Runs beside |
|---|---|---|
| [fbmcp-assist](assist/fbmcp-assist) | The chat of daph's AI mode. A model (local or cloud) reads data through fbmcp-query (the dashboard's domain only) and proposes dashboard tiles, which fbmcp-c checks. Compiles in each domain's texts from `domains/`. Keeps no data, changes nothing. | fbmcp-c and fbmcp-query |

The services (`fbmcp-query`, `fbmcp-admin`, `fbmcp-assist`, and the domains' own servers such as `fbmcp-houses-mcp`) compile in [fbmcp-a](../fbmcp-a)'s client library, so its source must be next to `fbmcp-ai` (`../fbmcp-a`); CI checks it out from `.github/dependencies.env` (`FBMCP_A_REF`). They ask fbmcp-a to check tokens and exchange them, and never talk to Keycloak themselves.

fbme-mcp, fbmp-mcp and fbmdr-mcp are standalone: each needs only its own library's repo (`fbme`, `fbmp` or `fbmdr`) next to `fbmcp-ai`, not fbmcp-w. fbmcp-w-mcp runs fbmcp-w's own pipeline, so it needs `fbmcp-w` and all three library repos. Each server has its own install guide for AI agents in `docs/agent-install.md`.

## Documentation

- [docs/architecture.md](docs/architecture.md): the inside of fbmcp-ai, with diagrams.
- [docs/system.md](docs/system.md): where fbmcp-ai sits in the fbmcp system.
