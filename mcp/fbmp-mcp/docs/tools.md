# Tools

All tools are read-only and idempotent. They read only files inside the allowed folders (`--root`).

A good order for an agent: `list_parsers`, then `try_parser` on a few lines until the records look right, then `parse_files` or `count_matches` on whole files.

## The `parse` object

Every tool that parses takes `parse`, the same object as a workflow config's `"parse"` section in fbmcp-w. It is read with the same rules, so unknown keys are errors. The server keeps its own copy of this model (`src/Fbmcp.FbmpMcp/ParseSection.cs`).

| Key | Meaning |
|---|---|
| `parser` | `lines`, `pattern`, `jsonl`, `syslog`, `logfmt`, `csv`, `xml`, or a plugin's parser. Required. |
| `settings` | The parser's settings ([fbmp's parsers](../../../../fbmp/docs/features/parsers.md)). Values may be strings, numbers, booleans or lists. |
| `options` | `multiline`, `keepMalformed`, `defaultYear`, `lineNumbers`, `maxRecords`, `encoding` (`auto`, `utf8`, `utf16le`, `utf16be`, `windows1250`-`windows1258`, `iso88591`, `iso88592`, `iso88597`, `iso885915`), `assumeSorted`, `copyStrings`. |
| `filter` | Which records to keep. Left out: all. One operator per node: `all`, `none`, `timeRange`, `contains`, `equals`, `prefix`, `exists`, `regex`, `and`, `or`, `not`. Text operators test the raw record, or the attribute named in `attribute`. |
| `context` | Ignored here, with a warning: the server uses one shared fbmp context. It still applies in a workflow run. |
| `plugins` | Refused. Plugins run native code, so only `--plugin` can load them. |

Warnings come back with the answer when a setting is one the parser does not read (fbmp ignores it without an error), or when a boolean setting has a value fbmp does not read as a boolean.

## Counts

- `seen`: records the parser read. With a filter, fbmp skips lines that cannot match without reading them, so `seen` can be lower than the number of lines.
- `kept`: records that passed the filter (all of them without a filter).
- `malformed`: lines the parser could not read. They are dropped unless `options.keepMalformed` is true.

## `list_parsers`

No arguments. Returns each built-in parser with its use, settings and the attributes it writes, the parsers added by plugins, and short help on `parse`, `filter` and `options`.

## `check_parse`

| Argument | Meaning |
|---|---|
| `parse` | Required |

fbmp builds the parser and the filter, exactly as a run would, and reading no file. Returns `ok`, the `error` to fix when it is false (an unknown parser, a pattern fbmp refuses, an invalid regex), and the warnings.

## `try_parser`

| Argument | Meaning |
|---|---|
| `parse` | Required |
| `text` | Log lines to parse. Give this or `file`. |
| `file` | A file in an allowed folder. Its first `maxBytes` bytes are read, cut after the last full line. |
| `maxBytes` | 1 to 1048576, default 65536 |
| `maxRecords` | Records to show, 1 to 200, default 20 |

- Returns the records (time, attributes, line number, raw text), the counts, and `keptWithoutTime`.
- When lines could not be read, `malformedSamples` shows up to 5 of them: the server parses the sample again with `keepMalformed` on and no filter.
- Warns when no record has a time (time filters and per-day counts need one), when more than half the records could not be read, and when the sample was cut.

## `parse_files`

| Argument | Meaning |
|---|---|
| `parse` | Required |
| `paths` | Files, folders, or globs such as `logs/*.log`. Required. |
| `glob` | For folders: which files, such as `**/*.log`. Default: every file below the folder. |
| `maxRecords` | Kept records to return, 1 to 500, default 50 |
| `maxFiles` | 1 to 1000, default 200. Files are taken in path order. |

- Parsing stops once `maxRecords` records are kept. `stoppedEarly` then says the counts cover only what was read until then. Use `count_matches` for totals.
- `perFile` gives each file's status and counts. A file fbmp could not read shows its status here, and the other files are still read.

## `count_matches`

| Argument | Meaning |
|---|---|
| `parse` | Required |
| `paths`, `glob` | As for `parse_files` |
| `groupBy` | An attribute to count the values of, such as `level` or `logger`. Records without it count as `""`. |
| `top` | groupBy values to return, the most frequent first, 1 to 200, default 20 |
| `perDay` | Also count kept records per UTC day |
| `maxFiles` | 1 to 5000, default 1000 |

- Returns totals, the first and last time among the kept records, `topValues` and `perDay` when asked, and `perFile`.
- With more than 50 files, `perFile` lists the 50 with the most kept records.
- Every kept record is held in memory while it is counted. fbmp's memory budget limits this; for very large sets, narrow the filter or the files.

## `try_rule`

Tests a business rule's step filters (fbmcp-w `docs/features/rules.md`) before the rule goes into a workflow.

| Argument | Meaning |
|---|---|
| `parse` | Required. The workflow's parse section. Its `filter` is not used: rule steps see every line |
| `rule` | Required. One entry of the workflow config's `rules.entries`, with the same keys |
| `text` or `file` | The lines to test, as for `try_parser` |
| `maxBytes` | Of `file`, 1 to 16777216, default 1048576 |
| `maxLines` | Matched lines to list, 1 to 200, default 30 |

fbmp tests every step's filter on each line as a match tag, like fbmcp-w does, and keeps only lines that match a step. For each step the answer gives the matched lines (`hits`), those without a time, those missing a `by` attribute (`attrs.<name>`), and up to 3 samples. `lines` lists the matched lines in file order with the steps each matched.

Warnings: a step that matches nothing, step lines without a time, a `by` attribute missing from step lines, a line that matches two steps, and a duration rule that does not have exactly two required steps. The tool tests the filters only; pairing steps into instances (per `by` key, in time order, within `within`) is fbmcp-w's job.

## `server_info`

No arguments. Returns the server and fbmp versions, the license state (`usable`, `inGrace`, `expiringSoon`, customer, expiry date), fbmp's threads and memory budget, the allowed folders, and the plugin parsers.

## Errors

The model sees a plain message for errors it can fix: a bad argument, an unknown key in `parse`, a path outside the allowed folders, a parser or filter fbmp refuses, and a missing license. A license message tells the agent to ask the user for the license, not to make one up.
