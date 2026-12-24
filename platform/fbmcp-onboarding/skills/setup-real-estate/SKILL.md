---
name: setup-real-estate
description: Set up the fbmcp suite for a real estate client from its approved X-Ray report - install, build the sales workflow from its records or a public register with addresses left out, add area charts and the resale rule, switch on My houses for owners, load the history, and prove sales and prices. Use after pains-real-estate, or to install or configure fbmcp for property data.
---

# Setup: real estate

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/setup.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the first
one step by step. Which workflow to start from, and what to change in it, is in [workflows.md](workflows.md). The result is a working
portal and `setup.json` with `"sector": "real-estate"`.

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## For real estate

- **My houses** needs its own service (`fbmcp-crud`, `FBMCP_CRUD_URL`), and shows only in the real estate workspace. Check in the release's
  `INSTALL.md` that it is installed. Record a check: two users each add a house, and neither sees the other's. Then delete both.
- The owner enters the first house together with you. Do not type in their data for them.
- A register is large. Load one year first and compare it, then the others.
- Compare the number of sales and the sum of prices with the X-Ray, and the median of one area and type with the register's own figures.
- Write a register's required words where users see them, when its licence asks for it.
- Build only the part the report promised. For a client with nothing but My houses, `workflows` and `totals` in `setup.json` stay empty, and the
  sign-off rests on the problems shown.

## Done when

The client signed off, `accepted` is set, and `check.py folder <client>` says `ok`.
