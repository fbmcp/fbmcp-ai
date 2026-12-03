# Architecture

## Where fbmdr-mcp fits

fbmdr-mcp is not part of a running fbmcp system. It gives an AI agent the same reporter that fbmcp-w runs, on the agent's own machine. The agent can write an fbmdr config or a workflow's `report` section, see the rows it makes from real data, and write report files.

```mermaid
flowchart LR
  A[MCP client] -- "MCP over stdio" --> M[fbmdr-mcp]
  M -- "P/Invoke, in-process" --> D[libfbmdr]
  M -- "reads" --> R[(JSON / NDJSON in --root folders)]
  M -- "run_report writes" --> O[(--output folder)]
```

- **Same code path as a run.** The config goes to fbmdr's own config loader (`FbmdrContext.FromConfig`) through fbmdr's C# binding, the one fbmcp-w also uses.
- **Only libfbmdr.** The server needs nothing from fbmcp-w, fbme or fbmp (see below).
- **The config is checked before fbmdr sees it.** `FbmdrEngine.ReadConfig` refuses plugins, and `${env:...}` without `--allow-env`, because fbmdr replaces those in every string of the config (`src/Fbmcp.FbmdrMcp/FbmdrEngine.cs`).
- **Previews use a reporter of their own.** `PreviewReporter` is a managed fbmdr reporter, registered as `mcp_preview` for each preview. It keeps the first rows, encoded by fbmdr's NDJSON encoder (`src/Fbmcp.FbmdrMcp/PreviewReporter.cs`).
- **One report at a time.** fbmdr's log callback is process-wide, so reports are serialized and each report's log lines are captured for its answer. Warnings and errors also go to stderr.
- **Stateless.** Each tool call loads its config into a new fbmdr context and frees it afterwards.

## One call, end to end

`run_report` with `input: "events.ndjson"`, `folder: "run1"`, and one reporter `{"type":"csv","path":"csv/report.csv"}`:

1. `PathGuard.OutputFolder` resolves `run1` inside the output folder, links included, and refuses it if it leads outside (`src/Fbmcp.FbmdrMcp/PathGuard.cs`).
2. `FbmdrEngine.ReadConfig` parses the config and refuses plugins and `${env:...}`.
3. `ReportTools.WriteProblems` refuses reporters that `run_report` does not allow, and `"path": "-"`.
4. `PathGuard.File` resolves the input inside the roots.
5. Each reporter path becomes a full path below `run1` (`csv/report.csv` → `<output>/run1/csv/report.csv`), checked again with `PathGuard.OutputFolder`. Existing files stop the call unless `overwrite` is true. Folders are made, because fbmdr does not make them.
6. `FbmdrEngine.Run` loads the config and runs `ReportFile` on the input. A cancelled call cancels the report.
7. `ReportTools.RunReport` returns the counts, each reporter's stats and the files written (`src/Fbmcp.FbmdrMcp/Tools/ReportTools.cs`).

## Code

| Path | What it does |
|---|---|
| `Program.cs` | Command line, hosting, the MCP server over stdio. Logs go to stderr, because stdout carries MCP messages. |
| `ServerOptions.cs` | The command-line options |
| `Commands.cs` | `--version` and `--check` (a small report through the preview reporter) |
| `PathGuard.cs` | The allowed folders, the output folder, link resolution. The same code as fbme-mcp's. |
| `FbmdrEngine.cs` | Loading libfbmdr and capturing its log lines, reading configs, running reports one at a time |
| `PreviewReporter.cs` | The in-memory reporter behind `preview_report` |
| `Tools/ReportTools.cs` | `list_reporters`, `check_config`, `preview_report`, `run_report`, `server_info` |
| `LibraryLocation.cs` | `--fbmdr-library`, and where libfbmdr is found |
| `Tools/ToolSupport.cs` | Turns errors the model can fix into messages it sees |

## The native library

fbmdr-mcp depends on nothing but the `fbmdr` repo:

- **Binding.** The project references `fbmdr/bindings/csharp/Fbmdr`, fbmdr's own C# binding. fbmcp-w uses the same binding.
- **Library.** `scripts/build-native.sh` (or `.ps1` on Windows) builds libfbmdr from the `fbmdr` repo with CMake into `native/<rid>/`. The project copies it to `runtimes/<rid>/native/` in the build and publish output, so a published folder holds libfbmdr and nothing else native.
- **Loading.** The binding loads the file in `FBMDR_LIBRARY`, else `runtimes/<rid>/native/`, else what .NET finds. `--fbmdr-library` sets `FBMDR_LIBRARY` (`LibraryLocation.cs`).
- **Versions.** There is no version check: the library is built for the server, from the same checkout.

## Tests

- `tests/Fbmcp.FbmdrMcp.Tests/ToolTests.cs` calls the tools directly: reporter help, typed preview rows and rejected records, record paths, file input, checks of good and bad configs, refusals (`${env:...}`, plugins, `http`, stdout, paths outside the output folder), written files, and overwrite.
- `StdioTests.cs` starts the real server process and talks to it with the MCP SDK's stdio client: it lists the tools, checks which are read-only, and calls `preview_report`.
