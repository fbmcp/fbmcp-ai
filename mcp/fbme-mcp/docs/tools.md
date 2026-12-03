# Tools

`list_files`, `read_file` and `server_info` are read-only. `extract_files` writes files, and only when the server has an output folder (`--output`).
All tools read only archives inside the allowed folders (`--root`).

A good order for an agent: `list_files` without `extract` to see what an archive holds, `read_file` to look at a log, then `list_files` with an `extract` section until it matches exactly the wanted files.

## The `extract` object

`list_files`, `read_file` and `extract_files` take an optional `extract`, the same object as a workflow config's `"extract"` section in fbmcp-w. It is read with the same rules, so unknown keys are errors. The server keeps its own copy of this model (`src/Fbmcp.FbmeMcp/ExtractSection.cs`).

| Key | Meaning |
|---|---|
| `kind` | `zip` (default), `cab`, `zipWithCab`, `cabWithZip`, `cabWithCab`. The nested kinds read the files of archives inside archives. |
| `format`, `innerFormat` | Instead of `kind`: format names (`zip`, `cab`). |
| `folder` | The folder inside the archive to look in. `""` or left out: the root. |
| `match` | `extensions` (`[".log"]`), `globs` (on the file name), `pathGlobs` (on the path below `folder`, `**` crosses folders), `recursive` (sub-folders too; default false), `caseSensitive`. A file must match every part that is set. |
| `nested` | For nested kinds: `innerDetect` (`extension` or `magic`), `innerFolder` (where the inner archives are), `innerZipMode`. |
| `ioMode` | `auto`, `read`, `map`. |
| `context`, `strategy`, `callback`, `hints` | Ignored here, with a warning. They still apply in a workflow run. `callback.skipCrcCheck` is used. |
| `folderOutput` | Used by `extract_files` (`layout`, `skipTimestamps`, ...), except `overwrite`, which is the tool's own argument. |

Without `extract`, every file in every folder is matched, and the kind comes from the first archive's extension (`.cab` is `cab`, anything else `zip`).

Archives are read by their content, not their name. An archive of another kind than `kind` says is skipped with the status `SkippedKindMismatch`, and the answer says so.

## `list_files`

| Argument | Meaning |
|---|---|
| `archives` | Archive files, folders of archives, or globs such as `logs/*.zip`. Required. |
| `extract` | Optional, see above |
| `glob` | For folders: which archives, such as `**/*.zip`. Default: `**/*.zip`, or `**/*.cab` for the cab kinds. |
| `maxFiles` | Files to list, 1 to 1000, default 200. The totals cover all of them. |
| `maxArchives` | 1 to 5000, default 500. Archives are taken in path order. |

- Reads only the archive directories. Nothing is decoded, so it is fast on large archives.
- Each file: `archive`, `path`, `size` (uncompressed), `compressedSize`, `method`, `modified`, `innerArchive` for nested files, `readInPlace` when fbmp can parse it straight from the archive (stored files), and `status` and `hint` when fbme could not use it (for example encrypted).
- `byExtension` counts files and bytes per extension. `perArchive` gives each archive's file count and status.
- `modified` has no `Z` when the archive gives local time, as ZIP's DOS times do.
- `compressedSize` is 0 for CAB files: a CAB compresses whole folders, not single files.

## `read_file`

| Argument | Meaning |
|---|---|
| `archive` | One archive. Required. |
| `path` | The file's path inside the archive, as `list_files` shows it. Required. |
| `innerArchive` | For a file in an inner archive: that archive's path, as `list_files` shows it. |
| `extract` | Optional. For plain archives only `kind` matters; nested kinds need the `kind` and `nested` settings. |
| `maxBytes` | 1 to 1048576, default 65536 |

- Returns UTF-8 text, or UTF-16 when the file starts with a byte order mark. A file with zero bytes or mostly invalid UTF-8 is `binary`, with a hex preview of its first 256 bytes.
- When the file is longer than `maxBytes`, it is `cut` and its CRC is not checked. A whole file's CRC is checked.
- A cut never ends inside a UTF-8 character.

## `extract_files`

| Argument | Meaning |
|---|---|
| `archives`, `extract`, `glob`, `maxArchives` | As for `list_files` |
| `folder` | A folder name inside the output folder, such as `run1`. Empty: the output folder itself. Absolute paths and `..` that leads outside are refused. |
| `overwrite` | `error` (default), `skip`, `rename`, `replace` |
| `maxTotalBytes` | 1 to 100 GB, default 1 GB |

- Works only when the server was started with `--output`. Otherwise it explains how to turn it on.
- First adds up the matched files' sizes from the archive directories. When the total is above `maxTotalBytes`, nothing is written.
- With `overwrite: error`, fbme stops at the first file that already exists. That file gets `AlreadyExists`, and the files after it get `Cancelled`.
- Returns the counts, the failed files first and then the written ones (at most 100, with `writtenTo` relative to the output folder), and `perArchive`.
- The files are laid out as `folderOutput.layout` says: `perArchive` (default, one folder per archive), `relativeToFolder` or `flat`.

## `server_info`

No arguments. Returns the server and fbme versions, the license state (`usable`, `inGrace`, `expiringSoon`, customer, expiry date), the allowed folders, the output folder, and whether writing is allowed.

## Errors

The model sees a plain message for errors it can fix: a bad argument, an unknown key in `extract`, a path outside the allowed folders, a file not found in an archive, writing that is off, too much data, and a missing license. A license message tells the agent to ask the user for the license, not to make one up.
