# Workflows: financial data

Start from the workflow of the sector that the portal or the release already has (`list_workflows`, `get_workflow`; in a source checkout,
`fbmcp-workflows/financial/`). Change only what the table says.

| The files | Start from | Key |
|---|---|---|
| Hourly or finer bars, many files per symbol | `financial-binance-klines` | `["symbol", "interval", "@time"]` |
| Daily bars, one file per symbol | `financial-equities-ohlcv` | `["symbol", "@time"]` |

## What to change

| Part | How |
|---|---|
| Columns | With a header, `open=Open`. Without one, by position, `open=1` |
| Time | `time_format` `epoch_ms` for 13-digit numbers, `epoch` for 10; else `auto`, with `time_zone` when the bars have a time of day |
| `symbol` | A column, or `derive` with `fromFile` when it is in the file's name |
| `interval` | The same. Leave it out of the key when there is only one |
| `return_pct`, `spread` | Keep the shipped `expr` |
| `dataset.dashboard.currency` | The currency of the prices |
| `terminal` | The symbol, or the source's name when one file holds many symbols |
| Rule `busy-trading` | The client's limits. On `volume` when there is no `trades` |

## An API or a database

Use a `source` in place of `extract` and `terminal`. The cursor is the time or a growing id, so that each read takes only what is new. Set
`schedule.intervalSec` no shorter than the provider allows. `workflow_help` with section `source` has the settings.
