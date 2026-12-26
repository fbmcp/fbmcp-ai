# Native Engine Stdio MCP Servers

`fbmcp-ai` includes four local stdio MCP servers that wrap the native C++ engines (`fbme`, `fbmp`, `fbmdr`) and workflow runtime (`fbmcp-w`) for local inspection and workflow authoring.

## Common Architecture and Safety Controls

All four servers (`mcp/fbme-mcp`, `mcp/fbmp-mcp`, `mcp/fbmdr-mcp`, `mcp/fbmcp-w-mcp`) share the following design:
- **Startup integrity**: Call `Fbmcp.Integrity.StartupIntegrity.VerifyOnStartup("<server>")` before parsing arguments; exit code `2` on failure.
- **Stdio transport**: Use `.WithStdioServerTransport()`. All console logging is redirected to `stderr` (`LogToStandardErrorThreshold = LogLevel.Trace`, minimum level `Warning`) so `stdout` carries only MCP JSON-RPC frames.
- **CLI inspection commands**: `--check` (runs an end-to-end engine self-check and prints version, license state, and folders; exit `0` only on success), `--version`, and `--help` / `-h`.
- **Filesystem confinement (`PathGuard`)**: Tools can only read files under `--root <folder>` (repeatable; defaults to current directory). Write tools (`extract_files`, `run_report`, `run_workflow`) are disabled unless `--output <folder>` is explicitly passed, and can only write inside that folder.
- **Native library build**: Each server has `scripts/build-native.sh` and `scripts/build-native.ps1` to build the required native shared library from sibling repositories pinned in `.github/dependencies.env` (`FBME_REF`, `FBMP_REF`, `FBMDR_REF`, `FBMCP_W_REF`).

## 1. `fbme-mcp` (`mcp/fbme-mcp`, `Fbmcp.FbmeMcp`)

Wraps `libfbme` for listing, reading, and extracting ZIP and CAB archives (including nested archives) and testing workflow `extract` sections.

- **CLI options**: `--root <folder>`, `--output <folder>`, `--fbme-library <path>`, `--license-file <file>` (default: `FBME_LICENSE`, `FBME_LICENSE_FILE`, `fbme.lic`), `--check`, `--version`, `--help`.
- **Tools (`ArchiveTools`)**:
  - `list_files` (read-only) — Lists files inside archives, optionally filtered by a workflow `extract` object.
  - `read_file` (read-only) — Reads a file from inside an archive.
  - `extract_files` (write, destructive; requires `--output`) — Extracts matching files to the configured output folder.
  - `server_info` (read-only) — Reports `fbme` version, license state, and configured folders.

## 2. `fbmp-mcp` (`mcp/fbmp-mcp`, `Fbmcp.FbmpMcp`)

Wraps `libfbmp` for testing log parsers, filters, and rule steps on local files and developing workflow `parse` sections.

- **CLI options**: `--root <folder>`, `--plugin <file|folder>` (repeatable; plugins are loaded only at startup, never by tools), `--fbmp-library <path>`, `--license-file <file>` (default: `FBMP_LICENSE`, `FBMP_LICENSE_FILE`, `fbmp.lic`), `--check`, `--version`, `--help`.
- **Tools (`ParserTools`, `ParseTools`, `RuleTools` — all read-only)**:
  - `list_parsers` — Lists built-in and loaded plugin parsers.
  - `check_parse` — Validates a workflow `parse` configuration section.
  - `try_parser` — Runs a parser on sample lines.
  - `parse_files` — Parses local log files under allowed roots.
  - `count_matches` — Counts matching records across local files.
  - `try_rule` — Tests a business rule's steps against log lines.
  - `server_info` — Reports `fbmp` version, license state, and allowed folders.

## 3. `fbmdr-mcp` (`mcp/fbmdr-mcp`, `Fbmcp.FbmdrMcp`)

Wraps `libfbmdr` for validating, previewing, and writing CSV, JSON, Excel, SQLite, DuckDB, or HTTP reports from JSON/NDJSON inputs and testing workflow `report` sections.

- **CLI options**: `--root <folder>`, `--output <folder>`, `--allow-http` (enables the HTTP reporter in `run_report`; off by default), `--allow-env` (enables `${env:NAME}` expansion in configs; off by default), `--fbmdr-library <path>`, `--license-file <file>` (default: `FBMDR_LICENSE`, `FBMDR_LICENSE_FILE`, `fbmdr.lic`), `--check`, `--version`, `--help`.
- **Tools (`ReportTools`)**:
  - `list_reporters` (read-only) — Lists available `fbmdr` reporters and config help.
  - `check_config` (read-only) — Validates an `fbmdr` configuration.
  - `preview_report` (read-only) — Previews typed report rows from sample input using `PreviewReporter`.
  - `run_report` (write, destructive, open-world; requires `--output`) — Executes a report and writes output files.
  - `server_info` (read-only) — Reports `fbmdr` version, license state, and folders.

## 4. `fbmcp-w-mcp` (`mcp/fbmcp-w-mcp`, `Fbmcp.WorkerMcp`)

Wraps the `fbmcp-w` pipeline (`libfbme`, `libfbmp`, `libfbmdr`, and `Fbmcp.Config` / `Fbmcp.Pipeline`) to validate, preview, and run complete workflows on local archives.

- **CLI options**: `--root <folder>`, `--workflows <folder>` (read-only workflows directory), `--output <folder>`, `--license-dir <folder>` (directory containing `fbmcp-w.lic`, `fbme.lic`, `fbmp.lic`, `fbmdr.lic`), `--instance-id <id>` (default `fbmcp-w-mcp`, validated against `ConfigValidator.InstanceIdPattern`), `--allow-http`, `--allow-env`, `--check`, `--version`, `--help`.
- **Tools (`WorkflowTools`)**:
  - `workflow_help` (read-only) — Returns reference guidance for authoring `fbmcp-w` workflows.
  - `list_workflows` (read-only) — Lists workflows from `--workflows`.
  - `get_workflow` (read-only) — Reads a workflow definition from `--workflows`.
  - `validate_workflow` (read-only) — Validates a workflow JSON definition.
  - `preview_workflow` (read-only) — Runs a workflow preview over local archives without writing output files.
  - `run_workflow` (write, destructive, open-world; requires `--output`) — Runs a workflow and writes its reports.
  - `server_info` (read-only) — Reports versions, folders, and license statuses.
