---
name: setup-monitoring
description: Set up the fbmcp suite for a client with ATMs, kiosks, terminals or services from its approved X-Ray report - install, build the error, crash, device fault, reboot and rule workflows for its log format, test the outage and transaction rules on known cases, load the history, and prove the counts. Use after pains-monitoring, or to install or configure fbmcp for log monitoring.
---

# Setup: monitoring

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/setup.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the first
one step by step. Which workflow to start from, and what to change in it, is in [workflows.md](workflows.md). The result is a working
portal and `setup.json` with `"sector": "monitoring"`.

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## For fleets

- Find the terminal's name first. Every figure depends on it. `terminal.onMissing` `fail` is right for a fleet: better a failed run than
  events nobody owns.
- Write the pattern for one line, then the filter, then the rules. The skill `fbmcp-rule-from-logs` makes and tests a rule from sample lines.
- **Prove each rule on the known bad day** from the X-Ray, against the raw log, before showing hours to anyone. Do the same for a good
  day: it must find nothing.
- **Control totals:** the X-Ray's count is of all lines. Take the lines each filter keeps for one archive, counted without the suite (the
  operator runs `grep -c`, or the text search of their tool), and write that as the dataset's `controlTotals`, with the archive in `how`.
  Compare that archive's rows.
- Load rules before the history. An event rule covers only files read after it was saved.
- Attention needs some weeks of data before "unusual" means anything. Tell the client.
- The agent usually runs where the archives are, not beside the portal.

## Done when

The client signed off, `accepted` is set, and `check.py folder <client>` says `ok`.
