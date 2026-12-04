<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# fbmdr-mcp

fbmdr-mcp is an MCP server that lets AI agents use [fbmdr](../../../fbmdr), fbmcp's reporter, on local JSON and NDJSON files.
fbmdr turns records into typed rows and writes them as CSV, JSON, Excel, SQLite or DuckDB.
Agents use it to write and check an fbmdr config (or the `report` section of an fbmcp workflow), to preview the rows it makes, and to write report files.

It is a local server: the MCP client starts it and talks to it over stdio. There is no network, no sign-in and no port. fbmdr needs a license (see Build, test, run).

```
MCP client ──stdio──▶ fbmdr-mcp ──C API (in-process)──▶ libfbmdr
```

.NET 10 with the official C# MCP SDK. It needs only the fbmdr repo: it uses fbmdr's own C# binding (`fbmdr/bindings/csharp`) and builds libfbmdr itself.

## Tools

| Tool | Answers | Writes |
|---|---|---|
| `list_reporters` | The reporter types this fbmdr has, their options, and help on `input` and `fields` | No |
| `check_config` | Whether a config loads and its reporters open, and whether `run_report` would accept it | No |
| `preview_report` | The first rows a config makes from sample input, typed, with counts of rejected records | No |
| `run_report` | Runs a config on one input file and writes its files into the output folder | Yes, only with `--output` |
| `server_info` | The fbmdr version and features, the license state, the folders, and what is allowed | No |

Details: [docs/tools.md](docs/tools.md).

A config is fbmdr's own JSON:

```json
{
  "input": {
    "format": "ndjson",
    "fields": [
      { "name": "id", "type": "int64" },
      { "name": "level" },
      { "name": "at", "type": "timestamp", "path": "$.time" }
    ]
  },
  "reporters": [{ "type": "csv", "path": "report.csv" }]
}
```

A workflow's `report` section in fbmcp-w is this config without `input`: fbmcp-w fills `input` in from the parsed records.

## Safety

- The tools read input only inside the folders given with `--root`. The default is the folder the server starts in. Symbolic links are resolved before the check.
- `run_report` is off unless the server is started with `--output <folder>`. Reporter paths must be relative, and are placed inside that folder, also when a link points elsewhere. Existing files are not replaced unless asked (`overwrite: true`).
- `run_report` allows only reporters that write files (`csv`, `json`, `xlsx`, `sqlite`, `duckdb`, `null`). The `http` reporter, which sends rows to a URL, needs `--allow-http`. Writing to stdout (`"path": "-"`) is refused, because stdout carries MCP messages.
- `${env:NAME}` in a config would put environment variables (such as tokens) into reports or requests. It is refused unless the server is started with `--allow-env`.
- Plugins run native code, so `runtime.plugin_dirs` and a reporter's `plugin` are always refused.
- `preview_report` never runs the config's reporters: it swaps them for an in-memory one. `check_config` opens file reporters only in a temporary folder that it removes.

## Build, test, run

You need the .NET 10 SDK, CMake 3.24 or later, a C/C++ compiler, and the `fbmdr` repo next to `fbmcp-ai`. No other repository is needed.

```sh
scripts/build-native.sh       # builds libfbmdr into native/<rid>/; once, and after fbmdr changes
dotnet build fbmdr-mcp.slnx
dotnet test fbmdr-mcp.slnx
FBMDR_LICENSE_FILE=/path/to/fbmdr.lic dotnet run --project src/Fbmcp.FbmdrMcp -- --check --root ~/data
```

- fbmdr needs a license token: `FBMDR_LICENSE` (the token), `FBMDR_LICENSE_FILE`, `--license-file`, or a `fbmdr.lic` file. Without it, `check_config`, `preview_report` and `run_report` fail; `list_reporters` and `server_info` still work. fbmdr's license is separate from fbme's, fbmp's and fbmcp-w's.
- The tests need a real license: `FBMDR_LICENSE` (CI: the GitHub secret of the same name), else fbmcp-l's issued CI license next to this checkout (`fbmcp-l/fbmdr/issued/fbmcp-ci.lic`). No build trusts fbmcp-l's test keys.
- The `duckdb` reporter exists only when fbmdr is built with `-DFBMDR_DUCKDB=ON` (not the default). `list_reporters` and `--check` show what this build has.
- `FBMCP_SRC` (or the MSBuild property `FbmcpSrc`) is the folder that holds the `fbmdr` repo, when it is not next to `fbmcp-ai`.
- On Windows, run `scripts/build-native.ps1` in a Developer PowerShell for VS 2022.

## Options

| Option | Meaning | Default |
|---|---|---|
| `--root <folder>` | A folder the tools may read input from. Repeat for more. Relative paths in tool calls start at the first one. | The current folder |
| `--output <folder>` | The only folder `run_report` may write to. Created if needed. | None: `run_report` is off |
| `--allow-http` | Let `run_report` use the `http` reporter | Off |
| `--allow-env` | Let configs use `${env:NAME}` | Off |
| `--license-file <file>` | The fbmdr license file | fbmdr's own search |
| `--fbmdr-library <path>` | libfbmdr to use, as a file or a folder | The copy the build put next to fbmdr-mcp |
| `--check` | Print the versions, the license state, reporters and folders, run a test report, and exit. Exit code 0 only if fbmdr can report. | |
| `--version` | Print the versions and exit | |

## Documentation

- [docs/agent-install.md](docs/agent-install.md): step-by-step install and connect instructions for AI agents, with a check after each step.
- [docs/tools.md](docs/tools.md): each tool, its arguments and its limits.
- [docs/architecture.md](docs/architecture.md): how the server is built and how a tool call becomes an fbmdr report.
