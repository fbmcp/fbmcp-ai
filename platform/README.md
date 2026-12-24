<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# Platform plugins

Claude Code plugins for the parts of fbmcp that belong to no single domain. The domains' own plugins are in
[../domains](../domains).

| Plugin | MCP servers | For |
|---|---|---|
| [fbmcp-admin](fbmcp-admin) | `fbmcp-admin` ([../mcp/fbmcp-admin](../mcp/fbmcp-admin)) at `${FBMCP_ADMIN_URL:-http://localhost:5110}/mcp` | Operators and admins configuring a portal: workflows and rules, thresholds, agents, licenses, AI mode. Skill `fbmcp-rule-from-logs`: a rule from pasted log lines, tested in the sandbox |
| [fbmcp-workflow-authoring](fbmcp-workflow-authoring) | `fbme-mcp`, `fbmp-mcp`, `fbmdr-mcp`, `fbmcp-w-mcp` (local, stdio) | Writing and checking fbmcp-w workflows for any domain on local archives |
| [fbmcp-onboarding](fbmcp-onboarding) | None | Bringing in a new client. Per domain, a skill each for the X-Ray of their data and infrastructure, for their problems and the report, and for setting up the suite. Uses the two plugins above |

## fbmcp-workflow-authoring

The four servers run on your machine, not beside fbmcp-c. Install each one first with its own guide
(`../mcp/<server>/docs/agent-install.md`). The plugin expects:

- The binaries in `~/.local/share/<server>/<server>`.
- The licenses in `~/.config/fbm/licenses` (`fbme.lic`, `fbmp.lic`, `fbmdr.lic`, and fbmcp-w's own).
- The folder to read as `FBMCP_DATA_ROOT`. The default is the folder Claude Code runs in.

A server whose binary is missing does not start; the others still do.

Install from the marketplace at the repository root:

```bash
claude plugin install fbmcp-workflow-authoring@fbmcp
```
