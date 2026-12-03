# Installing fbmcp-w-mcp: instructions for agents

This guide is for AI agents (Claude Code, Cursor, Gemini CLI and others) asked to install or connect the fbmcp-w-mcp MCP server.
Follow the steps in order. Each step has a check. Do not go to the next step until the check passes.

## What you are installing

- fbmcp-w-mcp is a local MCP server. The MCP client starts it as a program and talks to it over stdio. There is no URL, port or sign-in.
- It runs fbmcp-w workflows (fbme extracts, fbmp parses, fbmdr reports) on the ZIP and CAB archives in the folders it is given (`--root`).
- It reads workflow files from a workflows folder only if it is given one (`--workflows`), and never changes them.
- It writes files only with `run_workflow`, only into the folder given with `--output`, and only when that option is set.
- A run needs three licenses: fbmcp-w's, fbme's and fbmp's.

## Rules for agents

- **Give only the folders the user wants read** as `--root`. Do not give `/` or the user's home folder unless the user asks for it.
- **Add `--output` only if the user wants report files written**, and use a folder meant only for that, such as `~/fbmcp-w-out`. Never point it at a folder with other files in it, a repository, an fbmcp-w instance's folders, or the user's home folder.
- **Do not add `--allow-http` unless the user asks for it.** With it, `run_workflow` can send rows to any URL in a workflow, also to an fbmcp-c server.
- **Do not add `--allow-env` unless the user asks for it.** With it, a workflow can put environment variables, such as tokens, into reports and requests.
- **Never make up, edit or copy a license from somewhere the user did not point you to.** Ask the user for the license files. The test tokens in fbmcp-w's test vectors (`fbmcp-w/tests/TestVectors`) are for the repositories' own tests, and fbme and fbmp accept theirs only in a library built for testing.
- **Do not put license files or tokens in a folder that may be committed.**

## Step 1: Check the tools and the repositories

fbmcp-w-mcp needs five repositories, side by side in one folder:

```text
<parent>/
  fbmcp-ai/  fbmcp-w/  fbme/  fbmp/  fbmdr/
```

**Check** (from `fbmcp-ai/mcp/fbmcp-w-mcp`):

```bash
ls ../../../fbmcp-w/src/Fbmcp.Pipeline ../../../fbme/bindings/csharp ../../../fbmp/bindings/csharp ../../../fbmdr/bindings/csharp && dotnet --version && cmake --version | head -1
```

Expected: the four folders, a .NET SDK version 10.0.100 or later, and CMake 3.24 or later. You also need a C/C++ compiler (Xcode command line tools on macOS, gcc or clang on Linux, Visual Studio 2022 on Windows). If a repository is missing, ask the user where it is. If they are in another folder, set `FBMCP_SRC` to the folder that holds them, for every command below.

## Step 2: Build the native libraries

fbmcp-w-mcp builds its own copies of libfbme, libfbmp and libfbmdr into `native/<rid>/`.

**Check first** whether they are already built:

```bash
ls native/*/*fbme.* native/*/*fbmp.* native/*/*fbmdr.*
```

If all three exist and the user has not changed fbme, fbmp or fbmdr since, skip to step 3. Otherwise build them (several minutes; run it in the background):

```bash
scripts/build-native.sh
```

- On Windows, run `scripts/build-native.ps1` in a Developer PowerShell for VS 2022 instead.
- To run fbmcp-w-mcp's own tests, fbme and fbmp must accept the test license keys: build with `FBMCP_TEST_LICENSE_KEYS=1 scripts/build-native.sh`. Such a build is for development only. For the user's own use, build without it.

**Check:** run the `ls` command above again. The three libraries must exist.

## Step 3: Publish the server

Publish into a folder that stays, so the MCP client can start it later. A good place is the user's own tools folder, for example `~/.local/share/fbmcp-w-mcp`. Ask the user if you are not sure.

```bash
dotnet publish src/Fbmcp.WorkerMcp -c Release -o ~/.local/share/fbmcp-w-mcp
```

**Check:**

```bash
~/.local/share/fbmcp-w-mcp/fbmcp-w-mcp --version
```

Expected: `fbmcp-w-mcp 2.0.0, fbmcp-w <version>, fbme <version>, fbmp <version>, fbmdr <version>`. On Windows the program is `fbmcp-w-mcp.exe`. If it says a library was not found, run step 2, then this step again.

## Step 4: Set up the licenses

Ask the user for the three license files: `fbmcp-w.lic`, `fbme.lic` and `fbmp.lic`. Put them in one folder outside any repository, for example `~/.config/fbm/licenses`, with these names. If the user already runs fbmcp-w, its instance's `licenses/` folder has them.

**Check** (with the folder of archives the user wants read):

```bash
~/.local/share/fbmcp-w-mcp/fbmcp-w-mcp --check --root /path/to/archives --license-dir ~/.config/fbm/licenses
```

Expected, with exit code 0 (the features depend on the build):

```text
fbmcp-w-mcp 2.0.0, fbmcp-w <version>, fbme <version>, fbmp <version>, fbmdr <version>
fbmdr features: neon,curl,sqlite,xlsx
license fbmcp-w: Valid, expires <date or perpetual>
license fbme: Valid, expires <date or perpetual>
license fbmp: Valid, expires <date or perpetual>
roots: /path/to/archives
workflows: none (inline workflows only)
output: none (run_workflow is off)
http reporter: off, ${env:...}: off
run: ok
```

If a license line says `not usable`, tell the user which one and why, and do not try other files. A test license does not work with a production build.

## Step 5: Register the server in the MCP client

### Claude Code

```bash
claude mcp add --transport stdio --scope user fbmcp-w-mcp -- ~/.local/share/fbmcp-w-mcp/fbmcp-w-mcp --root /path/to/archives --license-dir /Users/me/.config/fbm/licenses
```

- Everything after `--` is the command and its options. Add more `--root <folder>` for more folders.
- If the user has an fbmcp-w instance and wants its workflows checked: add `--workflows /path/to/instance/workflows`.
- Only if the user wants report files written: add `--output /path/to/fbmcp-w-out` at the end.
- `--scope user` makes it available in all the user's projects. `--scope local` (the default) is this project only, for this user. `--scope project` writes `.mcp.json` for everyone; use it only if every user has the same paths, and never with license paths in a committed file.
- Use full paths. `~` is expanded by your shell here, but not inside a hand-written JSON file.

The resulting entry, if you prefer to write it by hand (in the client's settings):

```json
{
  "mcpServers": {
    "fbmcp-w-mcp": {
      "type": "stdio",
      "command": "/Users/me/.local/share/fbmcp-w-mcp/fbmcp-w-mcp",
      "args": ["--root", "/path/to/archives", "--license-dir", "/Users/me/.config/fbm/licenses"]
    }
  }
}
```

### Other MCP clients (Cursor, Gemini CLI, Claude Desktop, ...)

Use these values:

| Setting | Value |
|---|---|
| Transport | stdio |
| Command | The full path of the published `fbmcp-w-mcp` (or `fbmcp-w-mcp.exe`) |
| Arguments | `--root <folder>`, once per folder; `--license-dir <folder>`; `--workflows <folder>` and `--output <folder>` only if wanted |
| Environment | None needed with `--license-dir` |

Most clients take the same `mcpServers` JSON as above, in their own settings file.

### MCP Inspector

```bash
npx @modelcontextprotocol/inspector ~/.local/share/fbmcp-w-mcp/fbmcp-w-mcp --root /path/to/archives --license-dir ~/.config/fbm/licenses
```

**Check:** in Claude Code, run `claude mcp list`. Expected: `fbmcp-w-mcp` is listed as connected. In other clients, the server shows seven tools: `workflow_help`, `list_workflows`, `get_workflow`, `validate_workflow`, `preview_workflow`, `run_workflow`, `server_info`.

## Step 6: Try it

Ask the client to call `server_info`. Expected: every license is `usable`, `roots` lists the folders you gave, and `writingAllowed` is true only if you added `--output`.

Then ask: "Write an fbmcp-w workflow for the ERROR lines in the .log files of /path/to/archives/setup.zip, and show me the first rows." The agent should call `workflow_help`, then `validate_workflow` until `ok`, then `preview_workflow`.

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| `fbmcp-w has no usable license` | `fbmcp-w.lic` is not in the `--license-dir` folder, or is not valid. Ask the user for the license. |
| An issue says fbmp or fbme refuses the settings with `LicenseMissing` | `fbme.lic` or `fbmp.lic` is not in the `--license-dir` folder. An fbmcp-w license does not work for fbme or fbmp. |
| `... not found. Looked in: ...runtimes/...` | The libraries were not built before publishing. Do step 2, then step 3. |
| `'...' is outside the folders this server may read` | Add the folder with another `--root`, if the user wants it read. |
| `This server has no workflows folder` | Give the workflow inline, or add `--workflows <folder>` if the user wants a folder's workflows checked. |
| `Writing is off: this server was started without --output` | `run_workflow` needs `--output`. Add it only if the user wants report files. The other tools need no output folder. |
| `... is http ... without --allow-http` | Use a file reporter, or ask the user whether rows may be sent to that URL. |
| `... uses ${env:...} ... without --allow-env` | Write the value into the workflow, or ask the user whether environment variables may be used. |
| `... already exists in the output folder` | A run already wrote there. Use a new `folder`, or `overwrite: true` if the user wants it replaced or appended to. |
| The client shows the server as failed with no message | Run the exact command from the client's settings in a terminal with `--check`. It prints the reason. |
| `fbmcp-w-mcp: --root '...' is not a folder` | The folder does not exist. Fix the path in the client's settings. |

## Updating it

After fbmcp-w, fbme, fbmp, fbmdr or fbmcp-w-mcp changes: step 2 (if a library changed), then step 3. The client's settings stay the same. Restart the client's session so it starts the new server.

## Removing it

```bash
claude mcp remove --scope user fbmcp-w-mcp
```

```bash
rm -rf ~/.local/share/fbmcp-w-mcp
```

The output folder (`--output`) and the license folder are not removed: they hold the user's reports and licenses. Leave them to the user.
