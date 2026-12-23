<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# fbmcp-w-mcp

fbmcp-w-mcp is an MCP server that lets AI agents use [fbmcp-w](../../../fbmcp-w), fbmcp's worker, on local ZIP and CAB archives.
A workflow is fbmcp-w's whole job in one file: fbme extracts the files, fbmp parses and filters them, fbmdr reports the rows.
Agents use it to write and check a whole workflow, to see the rows, terminals and summary it gives on real archives, and to run it into report files.

It is a local server: the MCP client starts it and talks to it over stdio. There is no network, no sign-in and no port.

```
MCP client ──stdio──▶ fbmcp-w-mcp ──fbmcp-w's own runner (in-process)──▶ libfbme, libfbmp, libfbmdr
```

.NET 10 with the official C# MCP SDK. It uses fbmcp-w's own projects (`Fbmcp.Pipeline`, `Fbmcp.Config`): the same config loader, validation and `WorkflowRunner` as `fbmcp validate` and `fbmcp run`. It builds the three native libraries itself.

The other servers go deeper into one section each: [fbme-mcp](../fbme-mcp) (`extract`), [fbmp-mcp](../fbmp-mcp) (`parse`) and [fbmdr-mcp](../fbmdr-mcp) (`report`). This one puts the sections together.

## Tools

| Tool | Answers | Writes |
|---|---|---|
| `workflow_help` | How a workflow is built: its sections, the parsers and their settings, the filters, and the JSON Schema | No |
| `list_workflows` | The workflows in the workflows folder, with their revision, hash and problems | No |
| `get_workflow` | One workflow: the file and the effective config with defaults filled in | No |
| `validate_workflow` | Whether a workflow is valid, as `fbmcp validate` says, and whether `run_workflow` would accept it | No |
| `preview_workflow` | Runs a workflow on archives without its reporters: the first rows, files, terminals, summary and categories | No |
| `run_workflow` | Runs a workflow on archives and writes its report files and run record into the output folder | Yes, only with `--output` |
| `server_info` | The versions, the folders, what is allowed, and the three licenses | No |

Details: [docs/tools.md](docs/tools.md).

A workflow is fbmcp-w's own workflow file (fbmcp-w `docs/features/configuration.md`), given inline or by its id in the workflows folder:

```json
{
  "schemaVersion": 10,
  "id": "driver-logs",
  "extract": { "kind": "zip", "folder": "logs", "match": { "extensions": [".log"], "recursive": true } },
  "parse": {
    "parser": "pattern",
    "settings": { "pattern": "%{ts:iso8601} [%{level}] %{thread} %{logger}: %{msg}" },
    "filter": { "attribute": "level", "equals": "ERROR" }
  },
  "report": { "attributes": ["level", "msg"], "reporters": [{ "type": "sqlite", "path": "out/report.db", "mode": "append" }] }
}
```

## Safety

- The tools read archives only inside the folders given with `--root`. The default is the folder the server starts in. Symbolic links are resolved before the check. fbmcp-w's runner checks every archive against the same folders, also a holding archive for terminals.
- The workflows folder (`--workflows`) is only read. Nothing in it is changed or recorded as a revision.
- `preview_workflow` never runs a workflow's reporters: its rows go to a temporary file that is removed afterwards, and the summary and category reporters are dropped.
- `run_workflow` is off unless the server is started with `--output <folder>`. Reporter paths must be relative and are placed inside that folder, also when a link points elsewhere. Existing files are not replaced unless asked (`overwrite: true`).
- `run_workflow` allows only reporters that write files (`csv`, `json`, `xlsx`, `sqlite`, `duckdb`, `null`). The `http` reporter, which sends rows to a URL (also to fbmcp-c), needs `--allow-http`. Writing to stdout (`"path": "-"`) is refused, because stdout carries MCP messages.
- `${env:NAME}` in a workflow would put environment variables (such as tokens) into reports or requests. It is refused unless the server is started with `--allow-env`.
- Plugins run native code, so `parse.plugins`, `runtime.plugin_dirs` and a reporter's `plugin` are always refused.
- Runs here are for trying workflows. They are not written to an fbmcp-w audit trail, and nothing is sent to fbmcp-c unless an allowed `http` reporter does it.

## Licenses

A run needs the same three licenses as `fbmcp run`: fbmcp-w's own, fbme's and fbmp's (fbmcp-w `docs/features/licensing.md`). `preview_workflow` and `run_workflow` stop with a clear message when fbmcp-w's license is not usable; `validate_workflow` reports fbme's and fbmp's refusals as issues.

- With `--license-dir <folder>`, the server uses `fbmcp-w.lic`, `fbme.lic`, `fbmp.lic` and `fbmdr.lic` in that folder.
- Without it, fbmcp-w's own search, from the folder the server starts in: `FBMCP_W_LICENSE`, `FBMCP_W_LICENSE_FILE`, `./licenses/fbmcp-w.lic` and the standard places for fbmcp-w; `./licenses/fbme.lic`, `./licenses/fbmp.lic` and `./licenses/fbmdr.lic`, else the libraries' own search (`FBME_LICENSE*`, `FBMP_LICENSE*`, `FBMDR_LICENSE*`).

## Build, test, run

You need the .NET 10 SDK, CMake 3.24 or later, a C/C++ compiler, and the `fbmcp-w`, `fbme`, `fbmp` and `fbmdr` repos next to `fbmcp-ai`.

```sh
scripts/build-native.sh       # builds libfbme, libfbmp, libfbmdr into native/<rid>/; once, and after they change
dotnet build fbmcp-w-mcp.slnx
dotnet run --project src/Fbmcp.WorkerMcp -- --check --root ~/archives --license-dir ~/licenses
```

- The tests need real licenses: `FBMCP_W_LICENSE`, `FBME_LICENSE` and `FBMP_LICENSE` (CI: GitHub secrets of the same names), else fbmcp-l's issued CI licenses next to this checkout (`fbmcp-l/<product>/issued/fbmcp-ci.lic`). No build trusts fbmcp-l's test keys. Then `dotnet test fbmcp-w-mcp.slnx`.
- The server uses its own copies of the libraries, not fbmcp-w's `native/` folder (`Directory.Build.targets` leaves those out). They are built from the same checkouts as the C# bindings, so fbmcp-w's version check is off.
- `FBMCP_SRC` (or the MSBuild property `FbmcpSrc`) is the folder that holds the repos, when they are not next to `fbmcp-ai`.
- On Windows, run `scripts/build-native.ps1` in a Developer PowerShell for VS 2022 (not yet verified, as fbmcp-w's own Windows build).

## Options

| Option | Meaning | Default |
|---|---|---|
| `--root <folder>` | A folder the tools may read archives from. Repeat for more. Relative paths in tool calls start at the first one. | The current folder |
| `--workflows <folder>` | An fbmcp-w workflows folder (an instance's `workflowsDir`), to list, read and check its workflows by id. Never written. | None: workflows only inline |
| `--output <folder>` | The only folder `run_workflow` may write to. Created if needed. | None: `run_workflow` is off |
| `--license-dir <folder>` | The folder with `fbmcp-w.lic`, `fbme.lic`, `fbmp.lic` and `fbmdr.lic` | fbmcp-w's own search |
| `--instance-id <id>` | The id in every row's `instance` column | `fbmcp-w-mcp` |
| `--allow-http` | Let `run_workflow` use the `http` reporter | Off |
| `--allow-env` | Let workflows use `${env:NAME}` | Off |
| `--check` | Print the versions, licenses and folders, run a test workflow on a small ZIP, and exit. Exit code 0 only if it works. | |
| `--version` | Print the versions and exit | |

## Documentation

- [docs/agent-install.md](docs/agent-install.md): step-by-step install and connect instructions for AI agents, with a check after each step.
- [docs/tools.md](docs/tools.md): each tool, its arguments and its limits.
- [docs/architecture.md](docs/architecture.md): how the server is built and how a tool call becomes an fbmcp-w run.
