<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# fbmp-mcp

fbmp-mcp is an MCP server that lets AI agents use [fbmp](../../../fbmp), fbmcp's log parser, on local log files.
Agents use it to write and fix the `parse` section of an fbmcp workflow config, and to answer questions about log files directly, for example "how many timeouts per day are in these logs".

It is a local server: the MCP client starts it and talks to it over stdio. There is no network, no sign-in and no port.

```
MCP client ──stdio──▶ fbmp-mcp ──C API (in-process)──▶ libfbmp
```

.NET 10 with the official C# MCP SDK. It needs only the fbmp repo: it uses fbmp's own C# binding (`fbmp/bindings/csharp`) and builds libfbmp itself. Its `parse` object has the same keys as a workflow config's `parse` section, so a section checked here works in a workflow run. All tools are read-only.

## Tools

| Tool | Answers |
|---|---|
| `list_parsers` | Which parsers exist, their settings, and how to write `parse` and its filter |
| `check_parse` | Whether fbmp accepts a `parse` object, without reading files |
| `try_parser` | What the parser makes of a few lines (pasted text or the start of a file), and which lines it could not read |
| `parse_files` | The first kept records of whole files or folders, with counts per file |
| `count_matches` | How many records are kept, per file, per UTC day, and per value of one attribute |
| `try_rule` | Which lines a workflow rule's steps match, in order, with warnings, before the rule is saved |
| `server_info` | The fbmp version, the license state, and the folders the server may read |

Details: [docs/tools.md](docs/tools.md).

Every tool that parses takes `parse`: the same object as a workflow config's `"parse"` section.

```json
{
  "parser": "pattern",
  "settings": { "pattern": "%{ts:iso8601} [%{level}] %{logger}: %{msg}" },
  "filter": { "and": [ { "attribute": "level", "equals": "ERROR" }, { "contains": "timeout", "caseInsensitive": true } ] }
}
```

## Safety

- The tools read only files inside the folders given with `--root`. The default is the folder the server starts in. Symbolic links are resolved before the check, and linked folders are not entered when a folder is walked.
- Nothing is written. No tool runs a command or opens a network connection.
- Parser plugins run native code, so only the person who starts the server can load them (`--plugin`). A `parse` object with `plugins` is refused.
- Answers are capped: records are shortened (raw text to 500 characters, attribute values to 300), and lists have limits.

## Build, test, run

You need the .NET 10 SDK, CMake 3.24 or later, a C/C++ compiler, and the `fbmp` repo next to `fbmcp-ai`. No other repository is needed.

```sh
scripts/build-native.sh   # builds libfbmp into native/<rid>/; once, and after fbmp changes
dotnet build fbmp-mcp.slnx
dotnet test fbmp-mcp.slnx
dotnet run --project src/Fbmcp.FbmpMcp -- --check --root ~/logs
```

- fbmp needs a license token: `FBMP_LICENSE` (the token), `FBMP_LICENSE_FILE`, `--license-file`, or a `fbmp.lic` file.
- The tests need a real license: `FBMP_LICENSE` (CI: the GitHub secret of the same name), else fbmcp-l's issued CI license next to this checkout (`fbmcp-l/fbmp/issued/fbmcp-ci.lic`). No build trusts fbmcp-l's test keys.
- `FBMCP_SRC` (or the MSBuild property `FbmcpSrc`) is the folder that holds the `fbmp` repo, when it is not next to `fbmcp-ai`.
- On Windows, run `scripts/build-native.ps1` in a Developer PowerShell for VS 2022.

## Options

| Option | Meaning | Default |
|---|---|---|
| `--root <folder>` | A folder the tools may read. Repeat for more. Relative paths in tool calls start at the first one. | The current folder |
| `--plugin <file\|folder>` | An fbmp parser plugin to load at start. Repeat for more. | None |
| `--fbmp-library <path>` | libfbmp to use, as a file or a folder | The copy the build put next to fbmp-mcp |
| `--license-file <file>` | The fbmp license file | fbmp's own search |
| `--check` | Print the versions, the license state and the roots, parse a test line, and exit. Exit code 0 only if fbmp can parse. | |
| `--version` | Print the versions and exit | |

## Documentation

- [docs/agent-install.md](docs/agent-install.md): step-by-step install and connect instructions for AI agents, with a check after each step.
- [docs/tools.md](docs/tools.md): each tool, its arguments and its limits.
- [docs/architecture.md](docs/architecture.md): how the server is built and how a tool call becomes an fbmp parse.
