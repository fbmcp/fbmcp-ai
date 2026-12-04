# Tools

`list_reporters`, `check_config`, `preview_report` and `server_info` are read-only. `run_report` writes files, and only when the server has an output folder (`--output`).
All tools read input only inside the allowed folders (`--root`).

A good order for an agent: `list_reporters` to see the types and options, `check_config` until it says `ok`, `preview_report` on sample input until the rows look right, then `run_report`.

## The `config` object

Every tool except `list_reporters` and `server_info` takes `config`, an fbmdr config (fbmdr `docs/features/input-and-schema.md`):

| Key | Meaning |
|---|---|
| `runtime` | Optional: `threads`, `batch_rows`, `chunk_kb`, `memory_budget_mb`, `preserve_order`, `on_row_error` (`skip`, `null`, `fail`), `max_error_logs`. `plugin_dirs` is refused. |
| `input.format` | `auto` (default), `json` (one document) or `ndjson` (one document per line) |
| `input.records` | Where the records are: left out or `auto` (a top-level array gives one record per element), `$` (the whole document or line), or a path ending in `[*]` such as `$.data.items[*]` |
| `input.fields` | The columns, in order. Required. Each has `name`, `type` (`bool`, `int32`, `int64`, `float32`, `float64`, `timestamp`, `string`, `json`; default `string`), `path` (default `$.<name>`), `default`, `required`, and `format` for timestamps. |
| `reporters` | Where rows go. Each has `type`, an optional `name`, and the type's options (see `list_reporters`). A reporter's `plugin` is refused. |

- `${env:NAME}` anywhere in the config is refused unless the server has `--allow-env`.
- A workflow's `report` section in fbmcp-w is this config without `input`. To check one here, add the `input` that matches the workflow's records.
- A value that does not fit its field's type (for example `"oops"` for `int64`) makes the record a row error. With the default `on_row_error: skip`, the record is dropped and counted in `rowsRejected`.

## `list_reporters`

No arguments. Returns each reporter type this fbmdr has, its options, and whether `run_report` allows it on this server. Also returns fbmdr's features (for example `neon,curl,sqlite,xlsx`) and short help on `runtime`, `input` and `fields`.

## `check_config`

| Argument | Meaning |
|---|---|
| `config` | Required |

- fbmdr loads the config, so wrong types, bad paths and unknown keys show up.
- Each file reporter is opened once on an empty input, with its `path` moved into a temporary folder that is removed afterwards. Options a reporter refuses (for example a two-character `delimiter`) show up.
- `http` reporters are not contacted. They are listed with `checked: false`.
- Returns `ok`, the `error` to fix, the fields as fbmdr will read them (with the default paths filled in), the reporters, and `runReportProblems`: why `run_report` would refuse this config on this server (for example `http` without `--allow-http`, or `"path": "-"`).

## `preview_report`

| Argument | Meaning |
|---|---|
| `config` | Required. Its reporters are ignored. |
| `text` | JSON or NDJSON pasted in, at most 4 MB. Use this or `file`. |
| `file` | A JSON or NDJSON file in an allowed folder. Read whole. Use this or `text`. |
| `maxRows` | Rows to show, 1 to 500, default 20 |

- The config's reporters are replaced by an in-memory one, so nothing is written or sent.
- Rows are encoded by fbmdr's own NDJSON encoder: they show the typed values every reporter gets. Timestamps are ISO 8601 UTC text, nulls are `null`.
- Returns the columns with their types, the rows, the counts (`recordsIn`, `rowsOut`, `rowsRejected`, `bytesIn`, `elapsedMs`), fbmdr's log lines (the first rejected records, with their byte offset), and a note on what to do next.
- With `file`, the whole file is reported, so the counts cover all of it. Only the first `maxRows` rows are kept.

## `run_report`

| Argument | Meaning |
|---|---|
| `config` | Required, with at least one reporter |
| `input` | One JSON or NDJSON file in an allowed folder. Required. |
| `folder` | A folder inside the output folder, such as `run1`. Empty: the output folder itself. Absolute paths and `..` that leads outside are refused. |
| `overwrite` | `false` (default): stop before running if a target file exists. `true`: let reporters replace or add to it (`csv` `append`, `sqlite` `mode`). |

- Works only when the server was started with `--output`. Otherwise it explains how to turn it on.
- Allowed reporters: `csv`, `json`, `xlsx`, `sqlite`, `duckdb`, `null`, and `http` only with `--allow-http`.
- Each reporter's `path` (and an `http` reporter's `dead_letter_path`) must be relative. It is placed below `folder`, and its folders are made. `:memory:` is kept as it is. `"-"` (stdout) is refused.
- An `http` reporter's `ca_file` must be in an allowed folder.
- Returns the counts, each reporter's `rowsWritten`, `bytesWritten`, `requests` and `failures`, the files written (relative to the output folder, with their sizes), and fbmdr's log lines.
- A cancelled call stops the report.

## `server_info`

No arguments. Returns the server and fbmdr versions, fbmdr's features, the license (state, usable, in grace, expiring soon, customer and expiry), the allowed folders, the output folder, whether writing is allowed, and whether `http` and `${env:...}` are allowed.

## Errors

The model sees a plain message for errors it can fix: no usable fbmdr license (the message says to ask the user for one), a bad argument, a config fbmdr refuses, a reporter `run_report` does not allow, a path outside the allowed folders or the output folder, a file that already exists, and writing that is off. A failed report includes fbmdr's first warnings and errors.
