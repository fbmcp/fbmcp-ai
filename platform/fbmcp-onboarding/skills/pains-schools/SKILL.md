---
name: pains-schools
description: Lead the talk about a school client's problems after its X-Ray, and write the client's report - questions for the head, year heads, teachers, counsellors and administration, what each problem costs in time, which chart, rule or report answers it without exposing children, and what cannot be answered. Use after xray-schools, for a pain point discussion with a school, or to make or change its report.
---

# Problems and report: schools

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/pains.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the first
one step by step. The questions per role are in [questions.md](questions.md), the usual answers in [answers.md](answers.md). The result is
`pains.json` with `"sector": "schools"`, and the client's report.

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## For schools

- Cost is mostly hours, and children noticed too late. Do not turn a child into money.
- Ask **who may see what**. A viewer sees figures and student ids. Names stay masked for everyone but admins.
- Every answer about a group gives its size. Under 5 students, do not show it.
- "Which teacher has the worst marks?" is not something to build. Turn it into the question behind it: which classes need help?
- The data shows what goes together. It never proves why. Write answers that way.

## Done when

The client approved the report, and `check.py ready setup <client>` says `ready`. Next: `setup-schools`.
