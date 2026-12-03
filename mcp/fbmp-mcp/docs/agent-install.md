# Installing fbmp-mcp: instructions for agents

This guide is for AI agents (Claude Code, Cursor, Gemini CLI and others) asked to install or connect the fbmp-mcp MCP server.
Follow the steps in order. Each step has a check. Do not go to the next step until the check passes.

## What you are installing

- fbmp-mcp is a local MCP server. The MCP client starts it as a program and talks to it over stdio. There is no URL, port or sign-in.
- It runs fbmp, fbmcp's log parser, on log files in the folders it is given (`--root`). It reads files and writes nothing.
- fbmp needs a license token. Without one, every parse fails.

## Rules for agents

- **Never make up, edit or copy a license token from somewhere the user did not point you to.** Ask the user for the license file or token. The test token in fbmp's test vectors (`fbmp/testdata/license`) is for the repositories' own tests, and works only with a library built for testing (step 2).
- **Do not put a license token in a file that may be committed**, such as a project `.mcp.json`. Use `FBMP_LICENSE_FILE` with a path, or put the server in the user's own MCP settings (`--scope user` or `--scope local`).
- **Give only the folders the user wants read** as `--root`. Do not give `/` or the user's home folder unless the user asks for it.
- **Do not add `--plugin`** unless the user asks: a plugin is native code that runs inside the server.

## Step 1: Check the tools and the repositories

fbmp-mcp needs only two repositories, side by side in one folder:

```text
<parent>/
  fbmcp-ai/  fbmp/
```

It does not need fbmcp-w or the other libraries.

**Check** (from `fbmcp-ai/mcp/fbmp-mcp`):

```bash
ls ../../../fbmp/CMakeLists.txt ../../../fbmp/bindings/csharp && dotnet --version && cmake --version | head -1
```

Expected: the file and the folder, a .NET SDK version 10.0.100 or later, and CMake 3.24 or later. You also need a C/C++ compiler (Xcode command line tools on macOS, gcc or clang on Linux, Visual Studio 2022 on Windows). If `fbmp` is missing, ask the user where it is. If it is in another folder, set `FBMCP_SRC` to the folder that holds it, for every command below.

## Step 2: Build libfbmp

fbmp-mcp builds its own copy of libfbmp from the `fbmp` repo into `native/<rid>/`.

**Check first** whether it is already built:

```bash
ls native/*/*fbmp.*
```

If it exists and the user has not changed fbmp since, skip to step 3. Otherwise build it (a few minutes; run it in the background):

```bash
scripts/build-native.sh
```

- On Windows, run `scripts/build-native.ps1` in a Developer PowerShell for VS 2022 instead.
- To run fbmp-mcp's own tests, the library must accept the test license key: build with `FBMCP_TEST_LICENSE_KEYS=1 scripts/build-native.sh`. Such a build is for development only. For the user's own use, build without it.

**Check:** run the `ls` command above again. The library must exist.

## Step 3: Publish the server

Publish into a folder that stays, so the MCP client can start it later. A good place is the user's own tools folder, for example `~/.local/share/fbmp-mcp`. Ask the user if you are not sure.

```bash
dotnet publish src/Fbmcp.FbmpMcp -c Release -o ~/.local/share/fbmp-mcp
```

**Check:**

```bash
~/.local/share/fbmp-mcp/fbmp-mcp --version
```

Expected: `fbmp-mcp 2.0.0, fbmp <version>`. On Windows the program is `fbmp-mcp.exe`.

## Step 4: Set up the license

Ask the user for the fbmp license. They give you a license file (preferred) or a token.

- With a file: use `FBMP_LICENSE_FILE=<path to the file>` in step 5. Keep the file outside any repository.
- With a token: use `FBMP_LICENSE=<token>` in step 5, and only in the user's own (not committed) MCP settings.
- If a `fbmp.lic` file is already in `/etc/fbm/` (macOS, Linux) or `%ProgramData%\fbm\` (Windows), fbmp finds it by itself and you need neither.

**Check** (with the file, and the folder of logs the user wants read):

```bash
FBMP_LICENSE_FILE=/path/to/fbmp.lic ~/.local/share/fbmp-mcp/fbmp-mcp --check --root /path/to/logs
```

Expected, with exit code 0:

```text
fbmp-mcp 2.0.0, fbmp <version>
license: Valid (usable), customer <name>
roots: /path/to/logs
parse: ok
```

If it prints `fbmp has no usable license`, the token was not found or not accepted. Tell the user, and do not try other tokens.

## Step 5: Register the server in the MCP client

### Claude Code

```bash
claude mcp add --transport stdio --scope user --env FBMP_LICENSE_FILE=/path/to/fbmp.lic fbmp-mcp -- ~/.local/share/fbmp-mcp/fbmp-mcp --root /path/to/logs
```

- Everything after `--` is the command and its options. Add more `--root <folder>` for more folders.
- `--scope user` makes it available in all the user's projects. `--scope local` (the default) is this project only, for this user. `--scope project` writes `.mcp.json` for everyone; use it only without a token in it, and only if every user has the same paths.
- Use full paths. `~` is expanded by your shell here, but not inside a hand-written JSON file.

The resulting entry, if you prefer to write it by hand (in `.mcp.json` or the client's settings):

```json
{
  "mcpServers": {
    "fbmp-mcp": {
      "type": "stdio",
      "command": "/Users/me/.local/share/fbmp-mcp/fbmp-mcp",
      "args": ["--root", "/path/to/logs"],
      "env": { "FBMP_LICENSE_FILE": "/path/to/fbmp.lic" }
    }
  }
}
```

### Other MCP clients (Cursor, Gemini CLI, Claude Desktop, ...)

Use these values:

| Setting | Value |
|---|---|
| Transport | stdio |
| Command | The full path of the published `fbmp-mcp` (or `fbmp-mcp.exe`) |
| Arguments | `--root <folder>`, once per folder |
| Environment | `FBMP_LICENSE_FILE=<path>` (or `FBMP_LICENSE=<token>`) |

Most clients take the same `mcpServers` JSON as above, in their own settings file.

### MCP Inspector

```bash
npx @modelcontextprotocol/inspector -e FBMP_LICENSE_FILE=/path/to/fbmp.lic ~/.local/share/fbmp-mcp/fbmp-mcp --root /path/to/logs
```

**Check:** in Claude Code, run `claude mcp list`. Expected: `fbmp-mcp` is listed as connected. In other clients, the server shows six tools: `list_parsers`, `check_parse`, `try_parser`, `parse_files`, `count_matches`, `server_info`.

## Step 6: Try it

Ask the client to call `server_info`. Expected: `license.usable` is true and `roots` lists the folders you gave.

Then ask: "Which parser fits /path/to/logs/app.log? Try it on the first lines." The agent should call `list_parsers`, then `try_parser` with `file`, and adjust `parse` until the records have a time and named attributes.

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| `libfbmp was not found next to fbmp-mcp` | libfbmp was not built before publishing. Do step 2, then step 3. Or start with `--fbmp-library <path to libfbmp>`. |
| `fbmp has no usable license (LicenseMissing)` | No token found. Set `FBMP_LICENSE_FILE` or `FBMP_LICENSE` in the client's settings for this server (not only in your shell). |
| `fbmp has no usable license (LicenseInvalid)` or `(LicenseExpired)` | The token is wrong for this build or has expired. A test token does not work with a production build. Ask the user for a valid license. |
| `'...' is outside the folders this server may read` | Add the folder with another `--root`, if the user wants it read. |
| `fbmp refused the filter` with a `regex` | fbmp was built without PCRE2. Install PCRE2 and do step 2 and step 3 again, or use `contains`, `equals` or `prefix`. |
| The client shows the server as failed with no message | Run the exact command from the client's settings in a terminal with `--check`. It prints the reason. |
| `fbmp-mcp: --root '...' is not a folder` | The folder does not exist. Fix the path in the client's settings. |

## Updating it

After fbmp or fbmp-mcp changes: step 2 (if fbmp changed), then step 3. The client's settings stay the same. Restart the client's session so it starts the new server.

## Removing it

```bash
claude mcp remove --scope user fbmp-mcp
```

```bash
rm -rf ~/.local/share/fbmp-mcp
```
