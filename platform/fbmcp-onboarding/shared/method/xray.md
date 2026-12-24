# How an X-Ray is done

The X-Ray says what data a client has, what state it is in, and what their machines can carry. It changes nothing: the
client exports what they already export. The result is `xray.json` in the client folder.

Read [privacy.md](privacy.md) first. The paths below start at the plugin's folder, `${CLAUDE_PLUGIN_ROOT}`.

## 1. The client folder

Ask the operator where client folders live. It must be outside every repository. Make `<client>/`, with `samples/` and
`workflows/` in it. If it exists, read what is there and carry on from it.

## 2. List the sources

For each system the client works with, ask: what is in it, what can it export (CSV, Excel, XML, JSON, logs), who exports it,
how often, and where to. Write one `sources` entry each. Prefer an export that already runs by itself over a better one that
somebody must remember.

- **Files** are the normal case.
- **A database** (PostgreSQL, MySQL or MariaDB, SQL Server, SQLite, DuckDB) or **an API** is read directly. See step 4.
- **A PDF or a printed report** is not an export. Ask which system made it.

Ask for the exports as they are, **at least two from different days**, so that changes between them can be seen, and the
longest history they have.

## 3. Profile the files

Run this where the files are. It needs Python 3.9 and nothing else: copy `shared/scripts/readers.py` and
`shared/scripts/profile_data.py` to the client's machine, or run them here when the files may be here.

```bash
python3 profile_data.py <folder> --out profile.json --samples samples
```

The operator looks through `profile.json` before you read it. Then settle what the first run could not know, and run it again
per export:

| Option | When |
|---|---|
| `--time COLUMN` | It picked another date than the one the rows are about |
| `--key A,B` | You know what names one row. It then counts changed rows, and what will be stored |
| `--sum A,B` | The amounts the client trusts. They become control totals |
| `--personal A,B` | A column about people that it did not see |
| `--one-dataset NAME` | Files with different names are one export |
| `--date-order dmy` | `date_order_unknown`: the client told you |
| `--encoding windows-1253` | `encoding_guess`: Greek, `windows-1250` for Central Europe, and so on |
| `--header no` | The first row is data |
| `--record-path /A/B` | An XML export has more than one kind of record |
| `--only "Sheet"` | One sheet of a workbook |

A `.cab` archive must be unpacked first: `tar -xf` on Windows 10 or newer and on macOS, `cabextract` on Linux.

### What each finding means for the setup

| Code | Do this |
|---|---|
| `mixed_decimals`, `odd_numbers`, `not_numbers` | One workflow reads one decimal mark (`parse.decimal`). Ask which is right. Values in the other form are not counted |
| `mixed_date_order`, `mixed_dates` | Ask how it happened. Two exports with one form each become two workflows |
| `title_rows` | `extract.skipRows`, with the count the profile gives. Excel leaves blank rows out before it counts |
| `columns_changed` | Ask when and why. Fields missing in old files stay empty |
| `rows_read_again` | `dedupe: true`, and a key |
| `key_not_unique` | Order lines share a key rightly. Otherwise the key needs one more field |
| `repeated_rows` | With `dedupe` one of them is stored. Ask if two equal rows can both be real |
| `not_sorted` | It still loads. Say so in `problems`: an export sorted by time loads faster, and rules on events need the right order |
| `missing_periods` | Closed days, or lost exports? Ask |
| `clock_steps_back` | Durations from these logs can be wrong. Check some by hand |
| `spelled_differently` | One value written in two ways. A `derive` map joins them |
| `empty_column`, `hidden_sheet` | Leave it out, unless the client says it matters |

## 4. A database or an API

The profiler does not read these. Ask the operator, or the client's database person, to run read-only queries and to tell you
the results only: the table and column names with their types, the row count, the first and last time, the number of different
keys, the sums of the trusted amounts, the rows per day. Ask for a view, or for the query the client already uses for their own
export. For an API, ask for its documentation: the address, the sign-in kind, the paging, the fields, the limits.

Each workflow reads one source. A column that only grows (an id, or a last-changed time) lets later reads take only what is new.

## 5. Say what every field is

Go through the columns with someone who works with them. For each one that matters, write a `fields` entry:

- `column` is the client's name, `name` is the sector's (`fit.json` and the skill list them). Nothing has a sector name? Use
  lower case with `_`.
- `role`: `id` names one thing; `dimension` groups; `measure` is a number to add or average; `time`; `text`; `personal`.
- `meaning`: one sentence, with what is included: "Room revenue without VAT, on the day of the stay".
- `confirmed: true` only when the client said so. A guess from the header is not a confirmation.

A value worked out from the same row goes into `derived`: `occupancy` from `rooms_sold` and `rooms_available`.

Copy the format, the time and the issues from the profile. `controlTotals` come from the profile's `controlTotals.stored`:
that is what the portal must show later. Take sums for the amounts the client knows by heart, and round them to cents. For a log
workflow, `rows` is the number of lines the workflow will keep, so fill it in during setup when the filter is known, and say how
you counted in `how`.

## 6. The infrastructure

Go through [infrastructure.md](infrastructure.md).

## 7. The fit

```bash
python3 "${CLAUDE_PLUGIN_ROOT}/shared/scripts/check.py" fit <client>/xray.json "${CLAUDE_PLUGIN_ROOT}/skills/xray-<sector>/fit.json"
```

It marks every dashboard figure as yes, partly or no, and names what is missing. If a missing field exists under another name,
fix `fields`, never the fit. When most figures are "no", say it plainly: the suite does not fit this data.

## 8. Check, and hand over

```bash
python3 "${CLAUDE_PLUGIN_ROOT}/shared/scripts/check.py" ready pains <client>
```

Then tell the operator, in a few sentences: what data there is and how far back, the worst problems in it, what the dashboards
can and cannot show, and the open questions. Next is `pains-<sector>`.
