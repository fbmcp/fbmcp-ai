# Architecture

## Where fbmcp-w-mcp fits

fbmcp-w-mcp is not part of a running fbmcp system. It gives an AI agent the same worker that fbmcp-w runs, on the agent's own machine. The agent can write a whole workflow, check it as `fbmcp validate` does, see what it finds in real archives, and write the reports.

```mermaid
flowchart LR
  A[MCP client] -- "MCP over stdio" --> M[fbmcp-w-mcp]
  M -- "Fbmcp.Config, Fbmcp.Pipeline (in-process)" --> W[fbmcp-w runner]
  W -- "P/Invoke" --> N[libfbme, libfbmp, libfbmdr]
  W -- "reads" --> R[(archives in --root folders)]
  M -- "reads" --> F[(--workflows folder)]
  W -- "run_workflow writes" --> O[(--output folder)]
```

- **Same code path as a run.** A workflow is loaded by fbmcp-w's `ConfigLoader.LoadWorkflow`, checked by `ConfigValidator` and `NativeValidator`, and run by `WorkflowRunner.Run`, as in `fbmcp run` (fbmcp-w `src/Fbmcp.Cli/CliApp.cs`).
- **The workflow is checked before fbmcp-w sees it.** `WorkerEngine.Read` refuses plugins, and `${env:...}` without `--allow-env` (`src/Fbmcp.WorkerMcp/WorkerEngine.cs`).
- **Previews replace the reporters.** `preview_workflow` swaps `report.reporters` for one NDJSON file in a temporary folder and drops the summary and category reporters. The summary and categories still come back, from fbmcp-w's run result.
- **No instance.** There is no instance config, audit trail, work ledger, remote API or backup. The server gives the runner what `fbmcp run` would take from an instance: the allowed input roots (`--root`), the instance id (`--instance-id`), a work folder, and the fbme, fbmp and fbmdr license paths.
- **One run at a time.** Runs are serialized. fbmcp-w's shared fbme and fbmp contexts live for the whole process, as in `fbmcp serve`.

## One call, end to end

`run_workflow` with `workflowId: "driver-logs"`, `archives: ["inbox"]`, `glob: "*.zip"`, `folder: "run1"`, and one reporter `{"type":"sqlite","path":"out/report.db"}`:

1. `PathGuard.OutputFolder` resolves `run1` inside the output folder, links included, and refuses it if it leads outside (`src/Fbmcp.WorkerMcp/PathGuard.cs`).
2. `Licenses.RequireWorker` checks fbmcp-w's license (`src/Fbmcp.WorkerMcp/Licenses.cs`).
3. `WorkerEngine.Read` reads `driver-logs.json` from the workflows folder, and refuses plugins and `${env:...}`.
4. `WorkflowTools.RunProblems` refuses reporters that `run_workflow` does not allow, absolute paths and `"-"` (`src/Fbmcp.WorkerMcp/Tools/WorkflowTools.cs`).
5. `PathGuard.Expand` turns `inbox` and `*.zip` into archive files inside the roots.
6. Each reporter path becomes a full path below `run1` (`out/report.db` → `<output>/run1/out/report.db`), checked again with `PathGuard.OutputFolder`. Existing files stop the call unless `overwrite` is true.
7. `WorkerEngine.Load` loads the workflow as the file `driver-logs.json`, so the id check works as in fbmcp-w, and `WorkerEngine.Validate` runs fbmcp-w's own and native checks.
8. `WorkerEngine.Run` builds fbmcp-w's `RunRequest` (work folder `run1`, the roots, the license paths) and calls `WorkflowRunner.Run`. fbmcp-w makes the reporters' folders, writes the reports and `runs/<runId>/run.json`. A cancelled call cancels the run.
9. The tool returns the run's status, archives, files, counts, summary and categories, and the files written.

## Code

| Path | What it does |
|---|---|
| `Program.cs` | Command line, hosting, the MCP server over stdio. Logs go to stderr, because stdout carries MCP messages. |
| `ServerOptions.cs` | The command-line options |
| `Commands.cs` | `--version` and `--check` (a small workflow on a ZIP made for the check) |
| `PathGuard.cs` | The allowed folders, the output folder, link resolution. The same code as fbmdr-mcp's. |
| `Licenses.cs` | The fbmcp-w, fbme, fbmp and fbmdr licenses: `--license-dir`, or fbmcp-w's own search |
| `WorkerEngine.cs` | Loading the libraries, reading and checking workflows, validating them, running them one at a time |
| `Tools/WorkflowTools.cs` | `workflow_help`, `list_workflows`, `get_workflow`, `validate_workflow`, `preview_workflow`, `run_workflow`, `server_info` |
| `Tools/ToolSupport.cs` | Turns errors the model can fix into messages it sees |

## The native libraries

- **Bindings.** fbmcp-w's `Fbmcp.Native` references fbme's, fbmp's and fbmdr's own C# bindings (`bindings/csharp` in each repo). The server gets them through its reference to `Fbmcp.Pipeline`.
- **Libraries.** `scripts/build-native.sh` (or `.ps1` on Windows) builds libfbme, libfbmp and libfbmdr from their repos with CMake into `native/<rid>/`. The project copies them to `runtimes/<rid>/native/` in the build and publish output.
- **Not fbmcp-w's copies.** fbmcp-w's `Fbmcp.Native` would also copy fbmcp-w's own `native/` folder into every output that references it. `Directory.Build.targets` drops those files, so there is one copy of each library, built here.
- **Loading.** `WorkerEngine` calls fbmcp-w's `NativeLibraries.Initialize`, which finds the libraries in `runtimes/<rid>/native/` and points each binding at them.
- **Versions.** fbmcp-w checks the libraries against the versions its own native build recorded. The server turns that check off (`CheckVersions: false`): its libraries are built from the same checkouts as the bindings, not by fbmcp-w's build.

## Tests

- `tests/Fbmcp.WorkerMcp.Tests/ToolTests.cs` calls the tools directly on ZIPs made in the test: help, validation (good workflows, unknown keys, missing reporters, a parser fbmp does not have), refusals (plugins, `${env:...}`, `http`, stdout, absolute paths, paths outside the output folder, archives outside the roots), previews (rows, terminals, summary, folders and globs, no matching files, nothing written), runs (report and summary files, `run.json`, overwrite), the workflows folder, and licenses.
- `StdioTests.cs` starts the real server process and talks to it with the MCP SDK's stdio client: it lists the tools, checks which are read-only, and calls `validate_workflow`.
- The tests use real licenses (`TestLicense` in `tests/Fbmcp.WorkerMcp.Tests/TestSupport.cs`): the environment variables, else fbmcp-l's issued CI licenses. No build trusts fbmcp-l's test keys.
