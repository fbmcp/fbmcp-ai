# Installing fbmdr-mcp: instructions for agents

This guide is for AI agents (Claude Code, Cursor, Gemini CLI and others) asked to install or connect the fbmdr-mcp MCP server.
Follow the steps in order. Each step has a check. Do not go to the next step until the check passes.

## What you are installing

- fbmdr-mcp is a local MCP server. The MCP client starts it as a program and talks to it over stdio. There is no URL, port or sign-in.
- It runs fbmdr, fbmcp's reporter, on JSON and NDJSON files in the folders it is given (`--root`).
- It writes files only with `run_report`, only into the folder given with `--output`, and only when that option is set.
- fbmdr needs a license token. Without one, every report fails. It is not the same license as fbme's, fbmp's or fbmcp-w's.

## Rules for agents

- **Never make up, edit or copy a license token from somewhere the user did not point you to.** Ask the user for the license file or token. The tokens in fbmdr's test vectors (`fbmdr/testdata/license`) are signed with a test key that no build trusts.
- **Do not put a license token in a file that may be committed**, such as a project `.mcp.json`. Use `FBMDR_LICENSE_FILE` with a path, or put the server in the user's own MCP settings (`--scope user` or `--scope local`).
- **Give only the folders the user wants read** as `--root`. Do not give `/` or the user's home folder unless the user asks for it.
- **Add `--output` only if the user wants report files written**, and use a folder meant only for that, such as `~/fbmdr-out`. Never point it at a folder with other files in it, a repository, or the user's home folder.
- **Do not add `--allow-http` unless the user asks for it.** With it, `run_report` can send report rows to any URL in a config.
- **Do not add `--allow-env` unless the user asks for it.** With it, a config can put environment variables, such as tokens, into reports and requests.

## Step 1: Check the tools and the repositories

fbmdr-mcp needs only two repositories, side by side in one folder:

```text
<parent>/
  fbmcp-ai/  fbmdr/
```

It does not need fbmcp-w or the other libraries.

**Check** (from `fbmcp-ai/mcp/fbmdr-mcp`):

```bash
ls ../../../fbmdr/CMakeLists.txt ../../../fbmdr/bindings/csharp && dotnet --version && cmake --version | head -1
```

Expected: the file and the folder, a .NET SDK version 10.0.100 or later, and CMake 3.24 or later. You also need a C/C++ compiler (Xcode command line tools on macOS, gcc or clang on Linux, Visual Studio 2022 on Windows). If `fbmdr` is missing, ask the user where it is. If it is in another folder, set `FBMCP_SRC` to the folder that holds it, for every command below.

## Step 2: Build libfbmdr

fbmdr-mcp builds its own copy of libfbmdr from the `fbmdr` repo into `native/<rid>/`.

**Check first** whether it is already built:

```bash
ls native/*/*fbmdr.*
```

If it exists and the user has not changed fbmdr since, skip to step 3. Otherwise build it (a few minutes; run it in the background):

```bash
scripts/build-native.sh
```

- On Windows, run `scripts/build-native.ps1` in a Developer PowerShell for VS 2022 instead.
- The `duckdb` reporter is only there when fbmdr is built with `-DFBMDR_DUCKDB=ON`. Do not change the build for it unless the user asks.

**Check:** run the `ls` command above again. The library must exist.

## Step 3: Publish the server

Publish into a folder that stays, so the MCP client can start it later. A good place is the user's own tools folder, for example `~/.local/share/fbmdr-mcp`. Ask the user if you are not sure.

```bash
dotnet publish src/Fbmcp.FbmdrMcp -c Release -o ~/.local/share/fbmdr-mcp
```

Ask the user for the fbmdr license. They give you a license file (preferred) or a token.

- With a file: use `FBMDR_LICENSE_FILE=<path to the file>` below and in step 4. Keep the file outside any repository.
- With a token: use `FBMDR_LICENSE=<token>`, and only in the user's own (not committed) MCP settings.

**Check** (with the folder of data the user wants read):

```bash
FBMDR_LICENSE_FILE=/path/to/fbmdr.lic ~/.local/share/fbmdr-mcp/fbmdr-mcp --check --root /path/to/data
```

Expected, with exit code 0 (the reporters and features depend on the build):

```text
fbmdr-mcp 3.0.0, fbmdr <version>
features: neon,curl,sqlite,xlsx
license: Valid (usable), customer <name>
reporters: csv, http, json, null, sqlite, xlsx
roots: /path/to/data
output: none (run_report is off)
http reporter: off, ${env:...}: off
report: ok
```

On Windows the program is `fbmdr-mcp.exe`. If it says libfbmdr was not found, run step 2, then this step again. If it prints `fbmdr has no usable license`, the token was not found or not accepted. Tell the user, and do not try other tokens.

## Step 4: Register the server in the MCP client

### Claude Code

```bash
claude mcp add --transport stdio --scope user --env FBMDR_LICENSE_FILE=/path/to/fbmdr.lic fbmdr-mcp -- ~/.local/share/fbmdr-mcp/fbmdr-mcp --root /path/to/data
```

- Everything after `--` is the command and its options. Add more `--root <folder>` for more folders.
- Only if the user wants report files written: add `--output /path/to/fbmdr-out` at the end.
- `--scope user` makes it available in all the user's projects. `--scope local` (the default) is this project only, for this user. `--scope project` writes `.mcp.json` for everyone; use it only if every user has the same paths.
- Use full paths. `~` is expanded by your shell here, but not inside a hand-written JSON file.

The resulting entry, if you prefer to write it by hand (in `.mcp.json` or the client's settings):

```json
{
  "mcpServers": {
    "fbmdr-mcp": {
      "type": "stdio",
      "command": "/Users/me/.local/share/fbmdr-mcp/fbmdr-mcp",
      "args": ["--root", "/path/to/data"],
      "env": { "FBMDR_LICENSE_FILE": "/path/to/fbmdr.lic" }
    }
  }
}
```

### Other MCP clients (Cursor, Gemini CLI, Claude Desktop, ...)

Use these values:

| Setting | Value |
|---|---|
| Transport | stdio |
| Command | The full path of the published `fbmdr-mcp` (or `fbmdr-mcp.exe`) |
| Arguments | `--root <folder>`, once per folder; `--output <folder>` only if report files should be written |
| Environment | `FBMDR_LICENSE_FILE=<path>` (or `FBMDR_LICENSE=<token>`) |

Most clients take the same `mcpServers` JSON as above, in their own settings file.

### MCP Inspector

```bash
npx @modelcontextprotocol/inspector -e FBMDR_LICENSE_FILE=/path/to/fbmdr.lic ~/.local/share/fbmdr-mcp/fbmdr-mcp --root /path/to/data
```

**Check:** in Claude Code, run `claude mcp list`. Expected: `fbmdr-mcp` is listed as connected. In other clients, the server shows five tools: `list_reporters`, `check_config`, `preview_report`, `run_report`, `server_info`.

## Step 5: Try it

Ask the client to call `server_info`. Expected: `license.usable` is true, `roots` lists the folders you gave, and `writingAllowed` is true only if you added `--output`.

Then ask: "Write an fbmdr config for /path/to/data/events.ndjson with its id, level and time, and show me the first rows." The agent should call `list_reporters`, then `preview_report` with `file`, and fix the fields until `rowsRejected` is 0.

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| `fbmdr has no usable license (LicenseMissing)` | No token found. Set `FBMDR_LICENSE_FILE` or `FBMDR_LICENSE` in the client's settings for this server (not only in your shell). An fbme, fbmp or fbmcp-w license does not work for fbmdr. |
| `fbmdr has no usable license (LicenseInvalid)` or `(LicenseExpired)` | The token is wrong for this build or has expired. A test token does not work with any build. Ask the user for a valid license. |
| `libfbmdr was not found next to fbmdr-mcp` | libfbmdr was not built before publishing. Do step 2, then step 3. Or start with `--fbmdr-library <path to libfbmdr>`. |
| `'...' is outside the folders this server may read` | Add the folder with another `--root`, if the user wants it read. |
| `Writing is off: this server was started without --output` | `run_report` needs `--output`. Add it only if the user wants report files. The other tools need no output folder. |
| `Reporter 1 is http ... without --allow-http` | Use a file reporter, or ask the user whether rows may be sent to that URL. |
| `... uses ${env:...} ... without --allow-env` | Write the value into the config, or ask the user whether environment variables may be used. |
| `... already exists. Pick another folder or path, or set overwrite to true.` | A report already wrote there. Use a new `folder`, or `overwrite: true` if the user wants it replaced. |
| `this fbmdr does not know` a reporter type | The type is not in this build (for example `duckdb`). `list_reporters` shows what is. |
| The client shows the server as failed with no message | Run the exact command from the client's settings in a terminal with `--check`. It prints the reason. |
| `fbmdr-mcp: --root '...' is not a folder` | The folder does not exist. Fix the path in the client's settings. |

## Updating it

After fbmdr or fbmdr-mcp changes: step 2 (if fbmdr changed), then step 3. The client's settings stay the same. Restart the client's session so it starts the new server.

## Removing it

```bash
claude mcp remove --scope user fbmdr-mcp
```

```bash
rm -rf ~/.local/share/fbmdr-mcp
```

The output folder (`--output`) is not removed: it holds the reports the user wrote. Leave it to the user.
