---
name: pains-monitoring
description: Lead the talk about the problems of a client with a fleet of ATMs, kiosks, terminals or services after its X-Ray, and write the client's report - questions for operations, field service, support and management, what outages cost, which rule, dashboard or report answers each with their logs, and what cannot be answered. Use after xray-monitoring, for a pain point discussion about monitoring, or to make or change the report.
---

# Problems and report: monitoring

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/pains.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the first
one step by step. The questions per role are in [questions.md](questions.md), the usual answers in [answers.md](answers.md). The result is
`pains.json` with `"sector": "monitoring"`, and the client's report.

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## For fleets

- Ask for the last three tickets, and go through one of them line by line. "Which line told you?" gives you the rule.
- Settle what **down** means. Is supervisor mode down? A terminal without cash? One that is on, with no customers?
- Hours down is the number everybody wants. Two rules can cover the same hours (offline, and out of service): never add them up.
- The suite reads logs after they were collected. "Tell me within a minute" is **not** solved.

## Done when

The client approved the report, and `check.py ready setup <client>` says `ready`. Next: `setup-monitoring`.
