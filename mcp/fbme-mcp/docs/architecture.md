# Architecture

## Where fbme-mcp fits

fbme-mcp is not part of a running fbmcp system. It gives an AI agent the same extractor that fbmcp-w runs, on the agent's own machine. The agent can look into log archives and write a workflow's `extract` section, then check it on real archives before a run.

```mermaid
flowchart LR
  A[MCP client] -- "MCP over stdio" --> M[fbme-mcp]
  M -- "P/Invoke, in-process" --> E[libfbme]
  M -- "reads" --> R[(archives in --root folders)]
  M -- "extract_files writes" --> O[(--output folder)]
```

- **Same keys as a workflow.** The `extract` object has the keys of a workflow config's `extract` section, read with the same rules (unknown keys are errors). `ExtractSection.cs` holds the server's own copy of that model and its mapping to an fbme request, so the server does not depend on fbmcp-w. Requests run through fbme's own C# binding (`FbmeContext`), which fbmcp-w also uses.
- **Only libfbme.** The server needs nothing from fbmcp-w, fbmp or fbmdr (see below).
- **Each tool picks its output mode.** `list_files` uses locations (directories only), `read_file` uses callback (decoded bytes, one thread, stopped once it has enough), and `extract_files` uses folder (written files).
- **Stateless.** Each tool call is one or two fbme requests. Only the fbme context (threads, memory budget, license) is shared.

## One call, end to end

`extract_files` with `archives: ["incoming"]`, `folder: "run1"`, `extract: {"folder":"logs","match":{"extensions":[".log"],"recursive":true}}`:

1. `PathGuard.OutputFolder` resolves `run1` inside the output folder, links included, and refuses it if it leads outside (`src/Fbmcp.FbmeMcp/PathGuard.cs`).
2. `FbmeEngine.ReadSpec` reads `extract` with `ExtractJsonContext` (`src/Fbmcp.FbmeMcp/ExtractSection.cs`), and warns about the keys the tools ignore (`src/Fbmcp.FbmeMcp/FbmeEngine.cs`).
3. `PathGuard.Expand` turns `incoming` into its `*.zip` files, in path order, keeping only files inside the roots.
4. A locations request adds up the matched files' sizes. Over `maxTotalBytes`, the call stops here and nothing is written.
5. A folder request writes the files below `run1`. fbme checks each CRC and refuses unsafe names.
6. `ArchiveTools.ExtractFiles` reports what was written, what failed and why, and each archive's status (`src/Fbmcp.FbmeMcp/Tools/ArchiveTools.cs`).

## Code

| Path | What it does |
|---|---|
| `Program.cs` | Command line, hosting, the MCP server over stdio. Logs go to stderr, because stdout carries MCP messages. |
| `ServerOptions.cs` | The command-line options |
| `Commands.cs` | `--version` and `--check` (lists a small ZIP it writes to the temp folder) |
| `PathGuard.cs` | The allowed folders, the output folder, link resolution, folder walks and globs. The same code as fbmp-mcp's, with the output folder added. |
| `FbmeEngine.cs` | The shared fbme context, reading `extract`, running requests, status hints |
| `Tools/ArchiveTools.cs` | `list_files`, `read_file`, `extract_files`, `server_info` |
| `ExtractSection.cs` | The `extract` object (same keys as the workflow section) and how it becomes an fbme request |
| `LibraryLocation.cs` | `--fbme-library`, and where libfbme is found |
| `Tools/ToolSupport.cs` | Turns errors the model can fix into messages it sees |

## Archive statuses

fbme writes an archive record only for an archive that was skipped or failed as a whole (fbme `docs/features/limits-and-statuses.md`). `perArchive` therefore lists every input archive: `Ok` unless such a record names it, plus one line per failed inner archive.

## The native library

fbme-mcp depends on nothing but the `fbme` repo:

- **Binding.** The project references `fbme/bindings/csharp/Fbme`, fbme's own C# binding. fbmcp-w uses the same binding.
- **Library.** `scripts/build-native.sh` (or `.ps1` on Windows) builds libfbme from the `fbme` repo with CMake into `native/<rid>/`. The project copies it to `runtimes/<rid>/native/` in the build and publish output, so a published folder holds libfbme and nothing else native.
- **Loading.** The binding loads the file in `FBME_LIBRARY`, else `runtimes/<rid>/native/`, else what .NET finds. `--fbme-library` sets `FBME_LIBRARY` (`LibraryLocation.cs`).
- **Versions.** There is no version check: the library is built for the server, from the same checkout.

## Tests

- `tests/Fbmcp.FbmeMcp.Tests/ToolTests.cs` calls the tools directly, with ZIPs it builds and fbme's own test cabinets: listing, matching, kinds, nested archives, reading text, UTF-16 and binary files, writing, overwrite, size limits, and refused paths and links.
- `StdioTests.cs` starts the real server process and talks to it with the MCP SDK's stdio client: it lists the tools, checks which are read-only, and calls `read_file`.
