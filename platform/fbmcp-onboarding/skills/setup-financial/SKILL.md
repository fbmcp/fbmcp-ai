---
name: setup-financial
description: Set up the fbmcp suite for a client with market data from its approved X-Ray report - install, build the price and volume workflow for its files, API or database, set symbols, time zone, currency and key, add the unusual trading rules, load the history, and prove rows and volume. Use after pains-financial, or to install or configure fbmcp for price data.
---

# Setup: financial data

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/setup.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the first
one step by step. Which workflow to start from, and what to change in it, is in [workflows.md](workflows.md). The result is a working
portal and `setup.json` with `"sector": "financial"`.

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## For financial data

- Check the **time zone** on one known bar, such as the exchange's opening hour on a day the client names.
- Prices keep all their decimals. Compare the sum of volume, and the first and last close of two symbols, with the client's own source. A sum
  of prices proves nothing; use volume as the control total.
- A provider that corrects history needs `dedupe` with the key, and one export per run, oldest first.
- An API's key goes into `sources.env`, typed by the operator, and the host into the list of allowed hosts.
- A condition compared with the usual needs its days of history first: the first 30 days find nothing.

## Done when

The client signed off, `accepted` is set, and `check.py folder <client>` says `ok`.
