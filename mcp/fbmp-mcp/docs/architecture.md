# Architecture

## Where fbmp-mcp fits

fbmp-mcp is not part of a running fbmcp system. It gives an AI agent the same parser that fbmcp-w runs, on the agent's own machine, so the agent can write a workflow's `parse` section and check it on real logs before a run.

```mermaid
flowchart LR
  A[MCP client] -- "MCP over stdio" --> M[fbmp-mcp]
  M -- "P/Invoke, in-process" --> P[libfbmp]
  M -- "reads" --> F[(log files in --root folders)]
```

- **Same keys as a workflow.** The `parse` object has the keys of a workflow config's `parse` section, read with the same rules (unknown keys are errors). `ParseSection.cs` holds the server's own copy of that model, the filter compiler and the parser key list, so the server does not depend on fbmcp-w. Sessions are built with fbmp's own C# binding (`FbmpSession`), which fbmcp-w also uses.
- **Only libfbmp.** The server needs nothing from fbmcp-w, fbme or fbmdr (see below).
- **Stateless.** Each tool call builds its own session and frees it. Only the fbmp context (threads, memory budget, license) and the plugins loaded at start are shared.

## One call, end to end

`count_matches` with `paths: ["logs"]`, `glob: "**/*.log"`, `groupBy: "level"`:

1. `FbmpEngine.ReadSpec` reads `parse` with `ParseJsonContext` (`src/Fbmcp.FbmpMcp/ParseSection.cs`). It refuses `plugins`, and collects warnings for settings the parser does not read (`ParserCatalog`) (`src/Fbmcp.FbmpMcp/FbmpEngine.cs`).
2. `PathGuard.Expand` turns `logs` into files. It resolves symbolic links, walks the folder without entering linked folders, matches the glob, and keeps only files inside the roots (`src/Fbmcp.FbmpMcp/PathGuard.cs`).
3. `FbmpEngine.Session` maps `options` with `ParseMapping.ToFbmpSessionOptions`, compiles the filter, and creates the `FbmpSession`.
4. `FbmpSession.ParseFiles` parses all files in one native call. fbmp uses its own threads and skips lines that cannot match the filter.
5. `ParseTools.CountMatches` walks the kept records once, counting values of `level`, days and the first and last time. It adds the per-file counters from `FbmpResults.Inputs` (`src/Fbmcp.FbmpMcp/Tools/ParseTools.cs`).
6. The answer goes back to the client as JSON text.

## Code

| Path | What it does |
|---|---|
| `Program.cs` | Command line, hosting, the MCP server over stdio. Logs go to stderr, because stdout carries MCP messages. |
| `ServerOptions.cs` | The command-line options |
| `Commands.cs` | `--version` and `--check` |
| `PathGuard.cs` | The allowed folders, link resolution, folder walks and globs |
| `FbmpEngine.cs` | The shared fbmp context, plugins, reading `parse`, building sessions, turning records into output |
| `Tools/ParserTools.cs` | `list_parsers`, `check_parse`, `server_info` |
| `Tools/ParseTools.cs` | `try_parser`, `parse_files`, `count_matches` |
| `Tools/RuleTools.cs`, `RuleSection.cs` | `try_rule`: a rule's steps as fbmp match tags (`FbmpEngine.TaggedSession`) |
| `ParseSection.cs` | The `parse` object (same keys as the workflow section) and how it becomes an fbmp session and filter |
| `LibraryLocation.cs` | `--fbmp-library`, and where libfbmp is found |
| `Tools/ToolSupport.cs` | Turns errors the model can fix into messages it sees |

## The native library

fbmp-mcp depends on nothing but the `fbmp` repo:

- **Binding.** The project references `fbmp/bindings/csharp/Fbmp`, fbmp's own C# binding. fbmcp-w uses the same binding.
- **Library.** `scripts/build-native.sh` (or `.ps1` on Windows) builds libfbmp from the `fbmp` repo with CMake into `native/<rid>/`. The project copies it to `runtimes/<rid>/native/` in the build and publish output, so a published folder holds libfbmp and nothing else native.
- **Loading.** The binding loads the file in `FBMP_LIBRARY`, else `runtimes/<rid>/native/`, else what .NET finds. `--fbmp-library` sets `FBMP_LIBRARY` (`LibraryLocation.cs`).
- **Versions.** There is no version check: the library is built for the server, from the same checkout.

## Tests

- `tests/Fbmcp.FbmpMcp.Tests/ToolTests.cs` calls the tools directly with a temp folder as the only root: parsing, filters, malformed lines, warnings, globs, early stops, counts, and refused paths and links.
- `StdioTests.cs` starts the real server process and talks to it with the MCP SDK's stdio client: it lists the tools and calls `try_parser`.
