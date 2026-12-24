# How the suite is set up

Setup turns the approved report into a working portal, and proves it. The record is `setup.json`. Read
[privacy.md](privacy.md) first.

You need two more plugins of this marketplace: `fbmcp-admin` (to save configs in the portal) and `fbmcp-workflow-authoring` (to try
them on this machine). For the totals, use the sector's own plugin, `fbmcp-<sector>`.

## 1. Start

```bash
python3 "${CLAUDE_PLUGIN_ROOT}/shared/scripts/check.py" ready setup <client>
```

Stop when it does not say `ready`. Build only what the report promised.

## 2. Install

Follow the release's own `INSTALL.md`, on the client's host. It is the source; do not work from memory, and do not use the
`scripts/deploy-*.sh` of a source checkout. The operator runs the commands and types the secrets. In short:

1. Check the host against `infrastructure`: every `action` must be done.
2. The sign-in deployment, then the application deployment.
3. Licenses, one per product. A workflow that reads an API also needs fbma's, and one that reads a database fbmq's.
4. The first users in Keycloak, with the roles `viewer`, `operator` and `admin`.
5. The agent: the operator makes it and its token in the portal, and puts the token in `.env`.
6. Name, logo and colour (`BRAND_*`), when the client wants their own.

Record the versions, the addresses, the licenses' end dates and one `checks` entry per thing you verified: every service healthy, a
viewer and an admin can sign in, the agent is online (`list_agents`), a backup was made and restored.

## 3. Write the workflows

One workflow per dataset that the report uses. The skill's `workflows.md` says which shipped workflow to start from.

- **Ask the suite for the format.** Call `workflow_help`, without a section and then per section. Take `schemaVersion` from a workflow
  the portal already has, or from the help. Never from memory or from an old file.
- **Ids** are lower case, with the client's short name when one portal serves more than one.
- **Rename in `parse.settings.columns`** (`name=Client Column`), so the fields have the sector's names. The dashboards find them by
  those names and by `dataset.dashboard.slots`.
- **Name the time column `ts`** in `columns`: `ts=Arrival`. `time_keys` is then ignored. When a field is needed from the same column, name
  it twice: `ts=Arrival,arrival_date=Arrival`.
- **Worked-out fields** go into `derive` and `dataset.fields`, and never into `report.attributes`: the suite refuses that.
- **`derive` `map`** keeps only the values it lists. List every value of the profile, or use `fallback`.
- **`dateDiffDays`** (nights, days before arrival) needs `date_order` for dates like `02/11/2026`, and the second name above when one of the
  dates is the time column. When it cannot use a date, the field stays empty and the run has a warning that starts with `derive.`: read the
  warnings of every trial. In XML the time key cannot be used, so take the export's own column there, or leave the figure out.
- **`time_zone`** only for a column with a time of day. A plain date with a zone lands on the day before: `2026-11-01` in Athens becomes
  October 31.
- **Numbers:** `parse.decimal` from the X-Ray. **Dates:** `date_order`. **Text:** `parse.options.encoding`, written
  without the hyphens of the profile: `windows-1253` is `windows1253`, `utf-16-le` is `utf16le`.
- **Fields:** `dataset.fields` with the X-Ray's roles. Leave out what no answer needs.
- **Terminal:** `terminal.pattern` must give the same name for every file of an export: cut the date off. A name with the date in it
  makes every day's file a source of its own, and without a key an unchanged row then counts again.
- **Rows that come again:** `dataset.dedupe: true` with `dataset.key`.
- **Reporters:** keep the shipped `report.reporters` and `summary.reporters`. They send the rows to the portal.
- **XML:** the portal's setup wizard does not offer it. Write the config and save it as below.

Save each file as `<client>/workflows/<id>.json`.

## 4. Try them

On the made-up samples first; on real files only with consent.

| Source | How |
|---|---|
| Logs and archives | `preview_workflow`, or the portal's sandbox (`test_workflow_config` for pasted lines) |
| CSV, Excel, XML | The same. The sandbox reads at most 50,000 lines. `preview_workflow` refuses a workflow with `dedupe`, since it runs without the portal: leave out `dedupe` and `key` for the preview only |
| Database or API | The sandbox and `preview_workflow` refuse these. The operator runs `fbmcp run -w <id>` on the client's host, with the reporters changed to one `csv` file and `dedupe` and `key` taken out, and tells you the counts |

Look at `event_ts` first: the suite does not warn about rows without a time. Count the rows where it is empty. There must be none, or a
reason for each. If no row has a time although the time column is named twice, the worker is older than December 23, 2026 and must be rebuilt
first; its version number does not show this. Then check that `event_date` is the client's own day.

A try is good when every line is read (no malformed ones you cannot explain), every time is right **in the client's time zone**, the
numbers are numbers, the terminal is right, and personal fields have the role `personal`. Compare one row of the sample by hand.

## 5. Save them, and add the answers

1. `save_workflow_config`. Show the operator what it changes, and wait for their yes.
2. The rules, with the client's own limits and words. `preview_rule` shows what a `condition` would find in stored data, so save
   conditions after the load. For a rule about events, use the skill `fbmcp-rule-from-logs`.
3. The charts, as `dataset.views`.
4. For monitoring, `set_attention_thresholds`, only when the client's idea of unusual differs from the defaults.
5. AI mode only when the report promised it and data protection agreed. The operator types the key.

## 6. Load the history

**One export per run, oldest first**, whenever `dedupe` is on. All rows that one run reads for a key count as one version. When
thirty daily files go in together, a booking that changed has several rows, and all of them are counted.

- The agent takes every ready file of its input folder in one go. So give it one file at a time, and wait until its run has ended
  (`list_runs`) before the next. For a long history, the operator writes a small loop, or starts one run per file in the portal.
- Files that never repeat a row can go in together.
- Load one file first. Compare its rows with the profile. Then load the rest.
- An event rule covers only files read after it was saved. So save those rules before the load.

After the load, set up the daily way in: the client's export lands in the agent's folder, once a day. Watch the first one arrive.

## 7. Prove the numbers

Ask the portal for the X-Ray's control totals: rows (`count_matches` or `query_analytics`), the sums (`query_analytics`), the first and
last day. Write them to `<client>/portal.json`, exactly as the tool gave them; the script shows the shape. Then:

```bash
python3 "${CLAUDE_PLUGIN_ROOT}/shared/scripts/compare_totals.py" <client> <client>/portal.json
```

Never change a control total to make it fit. For each difference, find the reason: another decimal mark, rows without a time, a key
that is not unique, files loaded together, a file missing. Fix it and load again. A difference that is right (a filter the client asked
for) gets an `explanation`, with who agreed.

Then check one figure per dashboard against a report the client trusts. The control totals prove that the data arrived whole. Only
this proves that the figure means what they think.

## 8. Show it, and hand over

Go through `pains.json` with the client, problem by problem, on their own data. Record in `setup.json` `pains` where they saw the
answer, and whether it is one. Show an operator how to add a rule and read a failed run. Hand over the addresses, who to call, when the
licenses end, and how to back up.

Set `accepted` when the client signs. `check.py folder` refuses it while a total differs without an explanation, a promised problem was
not shown, a workflow is untested, or an installation check failed.
