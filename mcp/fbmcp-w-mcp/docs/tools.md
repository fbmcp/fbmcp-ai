# Tools

`workflow_help`, `list_workflows`, `get_workflow`, `validate_workflow`, `preview_workflow` and `server_info` are read-only. `run_workflow` writes files, and only when the server has an output folder (`--output`).
All tools read archives only inside the allowed folders (`--root`).

A good order for an agent: `workflow_help`, then `validate_workflow` until it says `ok`, `preview_workflow` on a few archives until the rows look right, then `run_workflow`, or save the file in the instance's workflows folder with the agent's own tools.

## The `workflow` and `workflowId` arguments

`validate_workflow`, `preview_workflow` and `run_workflow` take exactly one of:

| Argument | Meaning |
|---|---|
| `workflow` | An fbmcp-w workflow object, as in `workflows/<id>.json` (fbmcp-w `docs/features/configuration.md`). It needs an `id`. |
| `workflowId` | The id of a workflow file in the workflows folder (`--workflows`). Its `id` must equal the file name, as in fbmcp-w. |

- Relative paths in a workflow start at the workflows folder (or, without one, the first allowed folder), as they would for that file in fbmcp-w.
- `parse.plugins`, `runtime.plugin_dirs` and a reporter's `plugin` are refused: plugins run native code.
- `${env:NAME}` anywhere in the workflow is refused unless the server has `--allow-env`. Inside `source` it is allowed: such a workflow is only checked, and the variable is not read.

## `workflow_help`

No arguments. Returns a short guide to the sections (`extract`, `parse`, `report`, `bridge`, `terminal`, `summary`, `source`, `categories`), each built-in fbmp parser with its setting keys, the filter operators, and fbmcp-w's JSON Schema of the workflow file.

## `list_workflows`

No arguments. Needs `--workflows`. Returns each workflow file's id, description, latest saved revision (from fbmcp-w's history folder), config hash, and the number of errors and warnings fbmcp-w's own checks find. The native checks are left out here; `validate_workflow` does them.

## `get_workflow`

| Argument | Meaning |
|---|---|
| `workflowId` | Required |

Returns the file as written (comments dropped), the effective config with every default filled in (`${env:...}` not expanded), the hash, the latest saved revision, and the issues of fbmcp-w's own checks.

## `validate_workflow`

| Argument | Meaning |
|---|---|
| `workflow` or `workflowId` | Required, one of them |

- The checks of `fbmcp validate`: the JSON and its keys (unknown keys are errors), fbmcp-w's rules (ids, regexes, attributes, reporters, terminal, summary, categories), then fbme's context and fbmp's parser, settings and filter. No archive is read.
- Returns `ok`, the `issues` (`severity`, `path`, `message`), the hash, and `runWorkflowProblems`: why `run_workflow` would refuse the workflow on this server (for example `http` without `--allow-http`, an absolute reporter path, or `"path": "-"`).
- Without fbme's or fbmp's license, their checks fail with a license issue.
- A workflow with a `source` (an API or a database) is checked without connecting to it.

## `preview_workflow`

| Argument | Meaning |
|---|---|
| `archives` | Required. Files, folders or globs such as `"inbox/*.cab"`, at most 100 archives. |
| `workflow` or `workflowId` | Required, one of them |
| `glob` | For folders in `archives`: which files to take, such as `**/*.cab`. Default: every file. |
| `maxRows` | Rows to show, 1 to 200, default 20 |
| `maxRecords` | Stop parsing each file after this many records (`parse.options.maxRecords`), for large archives. Default 0: no limit. |

- Needs fbmcp-w's license, and fbme's and fbmp's.
- A workflow with a `source` is refused: it would read an API or a database, which the allowed folders do not limit. `run_workflow` refuses it too. Run it with `fbmcp run`.
- The workflow is validated first. With errors, the status is `invalid` and the `issues` say what to fix.
- `report.reporters` is replaced by one NDJSON file in a temporary folder, and the summary and category reporters are dropped. The temporary folder is removed afterwards. Nothing is written or sent.
- The rows are fbmcp-w's rows as every reporter gets them: the standard columns (`instance`, `run_id`, `terminal`, `archive`, `file`, `line`, `ts`, `raw`, ...) and one column per `report.attributes` entry. Text longer than 500 characters is shortened.
- Returns the status (`succeeded`, `partiallySucceeded`, `failed`, `cancelled`, or `invalid`), the error and warnings, each archive with its terminal and where it came from, the first 50 files (failed ones first) with fbme's and fbmp's status and record counts, the totals, the columns and rows, the summary groups and categories (first 100 each), and a note on what to look at next.

## `run_workflow`

| Argument | Meaning |
|---|---|
| `archives` | Required, as for `preview_workflow` |
| `workflow` or `workflowId` | Required, one of them |
| `glob` | As for `preview_workflow` |
| `folder` | A folder inside the output folder, such as `run1`. Empty: the output folder itself. Absolute paths and `..` that leads outside are refused. |
| `overwrite` | `false` (default): stop before running if a target file exists. `true`: let reporters replace or add to it (`sqlite` `mode`, `csv` `append`). |

- Works only when the server was started with `--output`. Otherwise it explains how to turn it on.
- Needs fbmcp-w's license, as `fbmcp run` does, and fbme's and fbmp's.
- Allowed reporters, in `report`, `summary` and `categories`: `csv`, `json`, `xlsx`, `sqlite`, `duckdb`, `null`, and `http` only with `--allow-http`.
- Each reporter's `path` (and an `http` reporter's `dead_letter_path`) must be relative. It is placed below `folder`. `:memory:` is kept as it is. `"-"` (stdout) is refused. An `http` reporter's `ca_file` must be in an allowed folder.
- fbmcp-w's run folder (`runs/<runId>/`, with `run.json`) is made below `folder` too. With `extract.strategy: folder`, the extracted files are there as well.
- Returns what `preview_workflow` returns without the rows, plus the run id, the files written (relative to the output folder, with their sizes) and the path of `run.json`.
- The run is not written to an fbmcp-w audit trail, and is not recorded as a workflow revision.
- A cancelled call stops the run.

## `server_info`

No arguments. Returns the versions of fbmcp-w-mcp, fbmcp-w, fbme, fbmp and fbmdr (with fbmdr's features), the allowed folders, the workflows folder, the output folder, whether writing, `http` and `${env:...}` are allowed, the instance id, and each license's state, whether it is usable, when it expires, and where it was found.

## Errors

The model sees a plain message for errors it can fix: a bad argument, a workflow that is not an object or has no valid `id`, a plugin or `${env:...}`, a reporter `run_workflow` does not allow, a path outside the allowed folders or the output folder, a file that already exists, writing that is off, no workflows folder, and a missing license.
