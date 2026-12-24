---
name: pains-hotels
description: Lead the talk about a hotel client's problems after its X-Ray, and write the client's report - questions for the general manager, revenue manager, front office, finance and owner, what each problem costs, which rule, chart or report answers it with the hotel's own data, and what cannot be answered. Use after xray-hotels, for a pain point discussion with a hotel, or to make or change its report.
---

# Problems and report: hotels

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/pains.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the first
one step by step. The questions per role are in [questions.md](questions.md), the usual answers in [answers.md](answers.md). The result is
`pains.json` with `"sector": "hotels"`, and the client's report.

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## For hotels

- Talk to the revenue manager and to finance separately. They often mean different things by "revenue".
- Settle the definitions while you talk, and write them into `xray.json` (`meaning`, `confirmed`): occupancy with or without out-of-order
  rooms, ADR with or without breakfast, what counts as cancelled, whether complimentary rooms are sold rooms.
- "What will next month look like?" becomes pace: the bookings we hold for it now, against the same point earlier. It is a comparison, not
  a forecast. It needs daily exports from the start, so it is **partly** until they have run long enough.
- Budgets against results, and local events, are **not** answered. Say so when they come up.

## Done when

The client approved the report, and `check.py ready setup <client>` says `ready`. Next: `setup-hotels`.
