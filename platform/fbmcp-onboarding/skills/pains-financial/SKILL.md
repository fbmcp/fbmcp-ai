---
name: pains-financial
description: Lead the talk about the problems of a client with market data after its X-Ray, and write the client's report - questions for traders, analysts, risk and data teams, which chart, rule or report answers each from price and volume data, and what fbmcp does not do (advice, forecasts, ledgers, live prices). Use after xray-financial, for a pain point discussion with a financial client, or to make or change its report.
---

# Problems and report: financial data

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/pains.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the first
one step by step. The questions per role are in [questions.md](questions.md), the usual answers in [answers.md](answers.md). The result is
`pains.json` with `"sector": "financial"`, and the client's report.

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## For financial clients

- **Data, never advice.** No answer says buy, sell or hold, or what a price will do. Leave out any problem that needs it, as **not** solved.
- When the X-Ray says the data does not fit, the report is one page: what they have, why the suite does not show it, and what would fit.
  Do not look for something to sell.
- Settle "unusual" with numbers: how many times the usual volume, compared with how many days?
- The client may not give their strategy away. You need the question, not the reason for it.

## Done when

The client approved the report, and `check.py ready setup <client>` says `ready`. Next: `setup-financial`.
