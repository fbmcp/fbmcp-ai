# Workflows: monitoring

Start from the workflow of the sector that the portal or the release already has (`list_workflows`, `get_workflow`; in a source checkout,
`fbmcp-workflows/alwayson/`). Change only what the table says.

| Dataset role | Start from | Notes |
|---|---|---|
| `errors` | `errors` | filter on the level |
| `warnings` | `warnings` | the same with another level |
| `crashes` | `unhandled-exceptions` | |
| `device-faults` | `dispense-errors`, `deposit-errors` | one per device the client asks about |
| `reboots` | `reboots` | the first line after a start |
| `rules` | `terminal-flows` | `parse.filter` `{"none": true}` and `dashboard.role` `rules`: it has rules and no rows |

The shipped ones read one maker's ATM trace. For another log, keep their `report`, `summary`, `categories` and `dashboard`, and write
`extract`, `parse`, `derive` and the filters again.

## What to change

| Part | How |
|---|---|
| `extract` | `kind` `zip`, `cab`, nested, or `file` for plain logs; `match.globs` for the log's name; `nested.innerDetect` `magic` when inner archives have odd names |
| `parse.parser` | `pattern` for most logs; `jsonl`, `logfmt` or `syslog` when the log is one |
| `parse.options.encoding` | From the profile. Windows logs are often `utf16le` |
| `parse.settings.time_zone` | The terminal's zone, when the log's times carry none |
| `terminal` | `archiveName` with a pattern, `archiveFile` when a file inside names it, `machineName` when the agent runs on the terminal |
| `derive` `area`, `fault_class` | The client's own words for parts and faults, as rules on `module` and `message`. The first that matches wins |
| `rules` | `by` with the transaction id when there is one; `within` as long as a case may really take; `reportOpen` true for outages |
| `dataset.dashboard.severity` | `critical` for crashes, down to `low` for warnings |

Logs that hold the whole day again in each archive need `dedupe: true`, and a terminal name without the date.
