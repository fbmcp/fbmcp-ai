---
name: xray-monitoring
description: X-Ray the logs and infrastructure of a client with a fleet - ATMs, kiosks, terminals, servers or services - before installing fbmcp: profile the log files and archives without showing customer data, find the lines for errors, outages, reboots and transactions, spot clock jumps and missing days, check the host, and show what the dashboards can fill. Use at the first visit to a monitoring client, or for an X-Ray, log audit or fit check.
---

# X-Ray: monitoring

You find out what a fleet writes down, and which of it answers a question.

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/xray.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the
first one step by step. This page adds what is special about monitoring. The result is `xray.json` in the client folder, with
`"sector": "monitoring"`. The figures and the fields they need are in [fit.json](fit.json).

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## What to ask for

- **The log archives as they are collected today**, for three terminals: one that works well, one that is bad, one of another model or
  software version. At least two days each.
- **A known bad day**: which terminal, when, and what happened in the client's own ticket. It proves later that a rule finds what it should.
- **The list of terminals**, with id, model and software version.
- **Who collects the logs**, how often, and what happens when a terminal cannot be reached.
- **What a day is worth**: how big is one terminal's archive, times the fleet, times the days to keep?

## Roles

A log is not one dataset. Each question reads the same files with another filter, so write one dataset per role the client needs:

| Role | The lines |
|---|---|
| `errors`, `warnings` | by level |
| `crashes` | unhandled exceptions, process ended |
| `device-faults` | errors of one device |
| `reboots` | the first line after a start |
| `rules` | state changes, transaction steps, checks and their answers |

Fields: `terminal` (often in the archive's name: write `column` as "archive name"), the time, `level`, `component`, `module`, `message`,
and for rules `state`, `step`, `transaction_id`. `area` and `fault_class` are worked out from `module` and `message`: put them in `derived`.

## Run the profiler

```bash
python3 profile_data.py <unpacked logs> --out profile.json --samples samples
```

- `.cab` archives must be unpacked first, also the ones inside them.
- `templates` are the lines that repeat, with numbers and texts taken out. Look there for the start and end of an outage, and the steps of
  a transaction. A line seen fewer than 5 times is only counted (`templatesHidden`), so ask the client's technician for the text of rare ones.
- The profiler finds the time and the usual level words. When levels are numbers, ask what each one means.

## Traps

- **Customer data.** Transaction logs hold card numbers, names and account numbers. The masking is good, not perfect: the operator looks
  through the templates and the sample first.
- **The clock steps back**, often while staff service a terminal. Sorted by time, "back in service" can then come before "out of service", and
  the hours are wrong. `clock_steps_back` shows it.
- **Local time or UTC?** Ask, and ask what happens at the change to summer time.
- **Lines without a time** usually belong to the line above, such as a stack trace.
- **The same log twice**: does each archive hold the whole log again, or only the new part? `rows_read_again` cannot see this for logs. Ask.
- **Logs that turn over**: how many days does the terminal keep? A terminal that was offline for longer has a hole.
- **No line for "all is well"**: a silent terminal may be fine, or dead.

## Done when

`check.py ready pains <client>` says `ready`, and the operator has heard the summary. Next: `pains-monitoring`.
