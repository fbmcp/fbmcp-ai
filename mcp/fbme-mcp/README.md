<!-- Copyright (c) 2026 Ioannis Brant-Ioannidis -->
<!-- SPDX-License-Identifier: MIT -->

# fbme-mcp

fbme-mcp is an MCP server that lets AI agents use [fbme](../../../fbme), fbmcp's extractor, on local ZIP and CAB archives, including archives inside archives.
Agents use it to see what log archives hold, to read a log inside an archive, and to write and check the `extract` section of an fbmcp workflow config.

It is a local server: the MCP client starts it and talks to it over stdio. There is no network, no sign-in and no port.

```
MCP client ──stdio──▶ fbme-mcp ──C API (in-process)──▶ libfbme
```

.NET 10 with the official C# MCP SDK. It needs only the fbme repo: it uses fbme's own C# binding (`fbme/bindings/csharp`) and builds libfbme itself. Its `extract` object has the same keys as a workflow config's `extract` section, so a section checked here works in a workflow run.

## Tools

| Tool | Answers | Writes |
|---|---|---|
| `list_files` | Which files are in the archives, or which ones an `extract` section matches: path, size, compression, time | No |
| `read_file` | The start of one file in an archive, as text (or a hex preview when it is binary) | No |
| `extract_files` | Writes the matched files into a folder inside the output folder | Yes, only with `--output` |
| `server_info` | The fbme version, the license state, and the folders | No |

Details: [docs/tools.md](docs/tools.md).

`list_files`, `read_file` and `extract_files` take an optional `extract`: the same object as a workflow config's `"extract"` section. Without it, every file is matched.

```json
{
  "kind": "zip",
  "folder": "logs",
  "match": { "extensions": [".log"], "recursive": true }
}
```

## Safety

- The tools read only archives inside the folders given with `--root`. The default is the folder the server starts in. Symbolic links are resolved before the check, and linked folders are not entered when a folder is walked.
- `extract_files` is off unless the server is started with `--output <folder>`. It writes only inside that folder, also when a link points elsewhere.
- `extract_files` adds up the sizes first (from the archive directories, decoding nothing) and refuses more than `maxTotalBytes` (default 1 GB). It never replaces existing files unless asked (`overwrite: replace`).
- fbme itself refuses unsafe names in archives, such as `../` paths (`PathRejected`).
- `read_file` returns at most 1 MB, and lists are capped.

## Build, test, run

You need the .NET 10 SDK, CMake 3.24 or later, a C/C++ compiler, and the `fbme` repo next to `fbmcp-ai`. No other repository is needed.

```sh
FBMCP_TEST_LICENSE_KEYS=1 scripts/build-native.sh   # builds libfbme into native/<rid>/; once, and after fbme changes
dotnet build fbme-mcp.slnx
dotnet test fbme-mcp.slnx
dotnet run --project src/Fbmcp.FbmeMcp -- --check --root ~/archives
```

- fbme needs a license token: `FBME_LICENSE` (the token), `FBME_LICENSE_FILE`, `--license-file`, or a `fbme.lic` file. fbme and fbmp have separate licenses.
- The tests use the test token from fbme's own license test vectors (`fbme/testdata/license/vectors.json`) and fbme's own test archives. It works only with a library built with `FBMCP_TEST_LICENSE_KEYS=1`, which is for development only. For real use, build without it: `scripts/build-native.sh`.
- `FBMCP_SRC` (or the MSBuild property `FbmcpSrc`) is the folder that holds the `fbme` repo, when it is not next to `fbmcp-ai`.
- On Windows, run `scripts/build-native.ps1` in a Developer PowerShell for VS 2022.

## Options

| Option | Meaning | Default |
|---|---|---|
| `--root <folder>` | A folder the tools may read archives from. Repeat for more. Relative paths in tool calls start at the first one. | The current folder |
| `--output <folder>` | The only folder `extract_files` may write to. Created if needed. | None: `extract_files` is off |
| `--fbme-library <path>` | libfbme to use, as a file or a folder | The copy the build put next to fbme-mcp |
| `--license-file <file>` | The fbme license file | fbme's own search |
| `--check` | Print the versions, the license state and the folders, list a test archive, and exit. Exit code 0 only if fbme can read archives. | |
| `--version` | Print the versions and exit | |

## Documentation

- [docs/agent-install.md](docs/agent-install.md): step-by-step install and connect instructions for AI agents, with a check after each step.
- [docs/tools.md](docs/tools.md): each tool, its arguments and its limits.
- [docs/architecture.md](docs/architecture.md): how the server is built and how a tool call becomes an fbme request.
