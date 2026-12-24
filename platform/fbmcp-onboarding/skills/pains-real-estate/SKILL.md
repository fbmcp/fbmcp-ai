---
name: pains-real-estate
description: Lead the talk about a real estate client's problems after its X-Ray, and write the client's report - questions for agents, investors, developers and owners who rent out homes, which chart, rule or My houses page answers each, and what cannot be answered (listings, valuations, forecasts). Use after xray-real-estate, for a pain point discussion about property, or to make or change its report.
---

# Problems and report: real estate

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/pains.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the first
one step by step. The questions per role are in [questions.md](questions.md), the usual answers in [answers.md](answers.md). The result is
`pains.json` with `"sector": "real-estate"`, and the client's report.

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## For real estate

- Ask first which side they are on: the **market**, or **their own houses**. The questions have little in common.
- The market side shows what was paid, in an area, for a type. It does not value a home. Say this early: most ask for it.
- A median needs enough sales. Agree with the client on the smallest number they would trust, and write it into the report.
- For My houses, the cost is time spent on spreadsheets, double bookings and forgotten repairs. Ask who will enter the data, and whether they
  will. Without that person, the verdict is **partly**.

## Done when

The client approved the report, and `check.py ready setup <client>` says `ready`. Next: `setup-real-estate`.
