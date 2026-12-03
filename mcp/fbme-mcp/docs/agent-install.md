# Installing fbme-mcp: instructions for agents

This guide is for AI agents (Claude Code, Cursor, Gemini CLI and others) asked to install or connect the fbme-mcp MCP server.
Follow the steps in order. Each step has a check. Do not go to the next step until the check passes.

## What you are installing

- fbme-mcp is a local MCP server. The MCP client starts it as a program and talks to it over stdio. There is no URL, port or sign-in.
- It runs fbme, fbmcp's extractor, on ZIP and CAB archives in the folders it is given (`--root`).
- It writes files only with `extract_files`, only into the folder given with `--output`, and only when that option is set.
- fbme needs a license token. Without one, every request fails. It is not the same license as fbmp's.

## Rules for agents

- **Never make up, edit or copy a license token from somewhere the user did not point you to.** Ask the user for the license file or token. The test token in fbme's test vectors (`fbme/testdata/license`) is for the repositories' own tests, and works only with a library built for testing (step 2).
- **Do not put a license token in a file that may be committed**, such as a project `.mcp.json`. Use `FBME_LICENSE_FILE` with a path, or put the server in the user's own MCP settings (`--scope user` or `--scope local`).
- **Give only the folders the user wants read** as `--root`. Do not give `/` or the user's home folder unless the user asks for it.
- **Add `--output` only if the user wants files extracted**, and use a folder meant only for that, such as `~/fbme-out`. Never point it at a folder with other files in it, a repository, or the user's home folder.
- **Ask before extracting large amounts.** `extract_files` refuses more than 1 GB unless asked for more; do not raise the limit without the user's yes.

## Step 1: Check the tools and the repositories

fbme-mcp needs only two repositories, side by side in one folder:

```text
<parent>/
  fbmcp-ai/  fbme/
```

It does not need fbmcp-w or the other libraries.

**Check** (from `fbmcp-ai/mcp/fbme-mcp`):

```bash
ls ../../../fbme/CMakeLists.txt ../../../fbme/bindings/csharp && dotnet --version && cmake --version | head -1
```

Expected: the file and the folder, a .NET SDK version 10.0.100 or later, and CMake 3.24 or later. You also need a C/C++ compiler (Xcode command line tools on macOS, gcc or clang on Linux, Visual Studio 2022 on Windows). If `fbme` is missing, ask the user where it is. If it is in another folder, set `FBMCP_SRC` to the folder that holds it, for every command below.

## Step 2: Build libfbme

fbme-mcp builds its own copy of libfbme from the `fbme` repo into `native/<rid>/`.

**Check first** whether it is already built:

```bash
ls native/*/*fbme.*
```

If it exists and the user has not changed fbme since, skip to step 3. Otherwise build it (a few minutes; run it in the background):

```bash
scripts/build-native.sh
```

- On Windows, run `scripts/build-native.ps1` in a Developer PowerShell for VS 2022 instead.
- To run fbme-mcp's own tests, the library must accept the test license key: build with `FBMCP_TEST_LICENSE_KEYS=1 scripts/build-native.sh`. Such a build is for development only. For the user's own use, build without it.

**Check:** run the `ls` command above again. The library must exist.

## Step 3: Publish the server

Publish into a folder that stays, so the MCP client can start it later. A good place is the user's own tools folder, for example `~/.local/share/fbme-mcp`. Ask the user if you are not sure.

```bash
dotnet publish src/Fbmcp.FbmeMcp -c Release -o ~/.local/share/fbme-mcp
```

**Check:**

```bash
~/.local/share/fbme-mcp/fbme-mcp --version
```

Expected: `fbme-mcp 2.0.0, fbme <version>`. On Windows the program is `fbme-mcp.exe`.

## Step 4: Set up the license

Ask the user for the fbme license. They give you a license file (preferred) or a token.

- With a file: use `FBME_LICENSE_FILE=<path to the file>` in step 5. Keep the file outside any repository.
- With a token: use `FBME_LICENSE=<token>` in step 5, and only in the user's own (not committed) MCP settings.
- If a `fbme.lic` file is already in `/etc/fbm/` (macOS, Linux) or `%ProgramData%\fbm\` (Windows), fbme finds it by itself and you need neither.

**Check** (with the file, and the folder of archives the user wants read):

```bash
FBME_LICENSE_FILE=/path/to/fbme.lic ~/.local/share/fbme-mcp/fbme-mcp --check --root /path/to/archives
```

Expected, with exit code 0:

```text
fbme-mcp 2.0.0, fbme <version>
license: Valid (usable), customer <name>
roots: /path/to/archives
output: none (extract_files is off)
list: ok
```

If it prints `fbme has no usable license`, the token was not found or not accepted. Tell the user, and do not try other tokens.

## Step 5: Register the server in the MCP client

### Claude Code

```bash
claude mcp add --transport stdio --scope user --env FBME_LICENSE_FILE=/path/to/fbme.lic fbme-mcp -- ~/.local/share/fbme-mcp/fbme-mcp --root /path/to/archives
```

- Everything after `--` is the command and its options. Add more `--root <folder>` for more folders.
- Only if the user wants files extracted: add `--output /path/to/fbme-out` at the end.
- `--scope user` makes it available in all the user's projects. `--scope local` (the default) is this project only, for this user. `--scope project` writes `.mcp.json` for everyone; use it only without a token in it, and only if every user has the same paths.
- Use full paths. `~` is expanded by your shell here, but not inside a hand-written JSON file.

The resulting entry, if you prefer to write it by hand (in `.mcp.json` or the client's settings):

```json
{
  "mcpServers": {
    "fbme-mcp": {
      "type": "stdio",
      "command": "/Users/me/.local/share/fbme-mcp/fbme-mcp",
      "args": ["--root", "/path/to/archives"],
      "env": { "FBME_LICENSE_FILE": "/path/to/fbme.lic" }
    }
  }
}
```

### Other MCP clients (Cursor, Gemini CLI, Claude Desktop, ...)

Use these values:

| Setting | Value |
|---|---|
| Transport | stdio |
| Command | The full path of the published `fbme-mcp` (or `fbme-mcp.exe`) |
| Arguments | `--root <folder>`, once per folder; `--output <folder>` only if files should be extracted |
| Environment | `FBME_LICENSE_FILE=<path>` (or `FBME_LICENSE=<token>`) |

Most clients take the same `mcpServers` JSON as above, in their own settings file.

### MCP Inspector

```bash
npx @modelcontextprotocol/inspector -e FBME_LICENSE_FILE=/path/to/fbme.lic ~/.local/share/fbme-mcp/fbme-mcp --root /path/to/archives
```

**Check:** in Claude Code, run `claude mcp list`. Expected: `fbme-mcp` is listed as connected. In other clients, the server shows four tools: `list_files`, `read_file`, `extract_files`, `server_info`.

## Step 6: Try it

Ask the client to call `server_info`. Expected: `license.usable` is true, `roots` lists the folders you gave, and `writingAllowed` is true only if you added `--output`.

Then ask: "What is in /path/to/archives/terminal1.zip? Show me the start of one of its logs." The agent should call `list_files` without `extract`, then `read_file` with a path from that list.

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| `libfbme was not found next to fbme-mcp` | libfbme was not built before publishing. Do step 2, then step 3. Or start with `--fbme-library <path to libfbme>`. |
| `fbme has no usable license (LicenseMissing)` | No token found. Set `FBME_LICENSE_FILE` or `FBME_LICENSE` in the client's settings for this server (not only in your shell). An fbmp license does not work for fbme. |
| `fbme has no usable license (LicenseInvalid)` or `(LicenseExpired)` | The token is wrong for this build or has expired. A test token does not work with a production build. Ask the user for a valid license. |
| `'...' is outside the folders this server may read` | Add the folder with another `--root`, if the user wants it read. |
| `Writing is off: this server was started without --output` | `extract_files` needs `--output`. Add it only if the user wants files extracted. `list_files` and `read_file` need no output folder. |
| An archive's status is `SkippedKindMismatch` | The archive is a ZIP and `extract.kind` says cab, or the other way round. Fix `kind`. fbme reads the content, not the file name. |
| `The matched files add up to ... more than maxTotalBytes` | Narrow `extract` or the archives. Raise `maxTotalBytes` only with the user's yes. |
| Files get `AlreadyExists` and `Cancelled` | `overwrite: error` stopped at a file that was already extracted. Use a new `folder`, or `overwrite: skip`. |
| The client shows the server as failed with no message | Run the exact command from the client's settings in a terminal with `--check`. It prints the reason. |
| `fbme-mcp: --root '...' is not a folder` | The folder does not exist. Fix the path in the client's settings. |

## Updating it

After fbme or fbme-mcp changes: step 2 (if fbme changed), then step 3. The client's settings stay the same. Restart the client's session so it starts the new server.

## Removing it

```bash
claude mcp remove --scope user fbme-mcp
```

```bash
rm -rf ~/.local/share/fbme-mcp
```

The output folder (`--output`) is not removed: it holds the files the user extracted. Leave it to the user.
