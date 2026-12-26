# Domain Packs

The `domains/` directory contains five vertical domain packs. Each pack serves two purposes:
1. **Embedded assistant configuration** compiled directly into `Fbmcp.Assist.dll`.
2. **Claude plugin package** registered in `.claude-plugin/marketplace.json` with `.claude-plugin/plugin.json`, `.mcp.json`, and domain skills.

## Registered Domains

| Order | ID | Title | Assistant Prompts | Domain Skills | Extra Components |
|---|---|---|---|---|---|
| 1 | `monitoring` | Monitoring | `assistant/prompt.md` | `skills/fbmcp-report` (`SKILL.md`, Python report builder/renderer + unit tests) | — |
| 2 | `schools` | Schools | `assistant/prompt.md` | `skills/fbmcp-school-insights` (`SKILL.md`) | — |
| 3 | `hotels` | Hotels | `assistant/prompt.md` | `skills/fbmcp-hotel-kpis` (`SKILL.md`) | — |
| 4 | `financial` | Financial | `assistant/prompt.md` | `skills/fbmcp-market-movers` (`SKILL.md`) | — |
| 5 | `real-estate` | Real estate | `assistant/prompt.md`, `assistant/houses.md` | `skills/fbmcp-property-market`, `skills/fbmcp-my-houses` | `mcp/fbmcp-houses-mcp` (`Fbmcp.Houses`) |

## `domain.json` Schema

Each domain directory contains a `domain.json` file read at runtime by `Fbmcp.Assist.Chat.Verticals`:
- `id` — Must match the folder name (`monitoring`, `schools`, `hotels`, `financial`, `real-estate`).
- `title` — Display name shown in `daph`.
- `order` — Sort order for `GET /v1/verticals`.
- `description` — Summary of the domain's data.
- `starters` — Non-empty list of starter questions for the chat UI.
- `houses` (`real-estate` only) — Starter questions for the `houses` vertical (`assistant/houses.md`).

## Compilation into `fbmcp-assist`

`assist/fbmcp-assist/src/Fbmcp.Assist/Fbmcp.Assist.csproj` includes:

```xml
<EmbeddedResource Include="$(FbmcpDomainsDir)*/domain.json;$(FbmcpDomainsDir)*/assistant/**/*">
  <LogicalName>domains/$([MSBuild]::MakeRelative('$(FbmcpDomainsDir)', '%(FullPath)').Replace('\', '/'))</LogicalName>
</EmbeddedResource>
```

At runtime, `Verticals.Load` reads every embedded `domains/<id>/domain.json` and `domains/<id>/assistant/prompt.md` from assembly resources, orders them by `(Order, Preset)`, and appends the built-in `general` fallback vertical for mixed dashboards. `Verticals.Houses` loads `domains/real-estate/assistant/houses.md` and `domain.json`'s `houses` starters. In Docker builds, `fbmcp-docker` supplies `../fbmcp-ai/domains` as the `fbmcp_ai_domains` build context.

## Monitoring Report Skill Scripts

`domains/monitoring/skills/fbmcp-report/` includes Python scripts and unit tests:
- `scripts/build_model.py` — Builds a structured report model from `fbmcp-query` outputs.
- `scripts/render.py` — Renders Markdown, Word (`.docx`), or PDF reports (optional dependencies in `requirements.txt`: `matplotlib>=3.8`, `python-docx>=1.1`, `reportlab>=4.0`).
- `scripts/reportlib.py` — Shared helpers.
- `tests/` — Standard-library `unittest` suite executed by CI (`python3 -m unittest discover -s tests`).
