# Platform Skills and Plugins

The `platform/` directory contains three cross-domain plugins registered in `.claude-plugin/marketplace.json` (version `4.0.0`).

## 1. `platform/fbmcp-admin`

- **Category**: `admin`
- **Plugin manifest**: `.claude-plugin/plugin.json`
- **MCP config**: `.mcp.json` (connects to the `fbmcp-admin` HTTP MCP server)
- **Skills**:
  - `skills/fbmcp-rule-from-logs/SKILL.md` — Guides operators through deriving and saving `fbmcp-c` business rules from log data using `fbmcp-admin` tools.

## 2. `platform/fbmcp-workflow-authoring`

- **Category**: `development`
- **Plugin manifest**: `.claude-plugin/plugin.json`
- **MCP config**: `.mcp.json` (connects to the four local stdio engine MCP servers: `fbme-mcp`, `fbmp-mcp`, `fbmdr-mcp`, `fbmcp-w-mcp`)
- Used to inspect local archives and logs, iterate on `extract`/`parse`/`report` sections, and validate complete `fbmcp-w` workflows locally.

## 3. `platform/fbmcp-onboarding`

- **Category**: `admin`
- Structured client onboarding toolkit covering all five sectors (`financial`, `hotels`, `monitoring`, `real-estate`, `schools`).

### Sector Skills (`skills/`)
Each of the five sectors has three skills:
- `xray-<sector>/` (`SKILL.md`, `fit.json`) — Data and infrastructure assessment.
- `pains-<sector>/` (`SKILL.md`, `questions.md`, `answers.md`) — Structured problem discovery and reporting.
- `setup-<sector>/` (`SKILL.md`, `workflows.md`) — Suite deployment setup and number verification.

### Shared Method, Schemas, and Python Scripts (`shared/`)
- **`shared/method/`**: Methodology documents (`infrastructure.md`, `pains.md`, `privacy.md`, `report.md`, `setup.md`, `xray.md`).
- **`shared/schemas/`**: JSON schemas validating onboarding artifacts (`xray.schema.json`, `pains.schema.json`, `setup.schema.json`).
- **`shared/scripts/`**:
  - `readers.py` — File readers for onboarding input datasets.
  - `profile_data.py` — Profiles client datasets for the X-Ray stage.
  - `compare_totals.py` — Compares source totals against ingested `fbmcp` totals to verify setup accuracy.
  - `check.py` — Validates onboarding JSON outputs against `shared/schemas/`.
  - `render_report.py` — Renders onboarding reports (optional dependencies in `shared/scripts/requirements.txt`: `python-docx>=1.1`, `reportlab>=4.0`).

### Tests (`tests/`)
Standard-library Python unit tests (`test_check.py`, `test_compare_totals.py`, `test_profile_data.py`, `test_render_report.py`) with fixtures under `tests/messy/<sector>/` and `tests/clients.py`, executed in CI via:

```bash
cd platform/fbmcp-onboarding && python3 -m unittest discover -s tests
```
