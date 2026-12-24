---
name: setup-hotels
description: Set up the fbmcp suite for a hotel client from its approved X-Ray report - install, build the bookings, daily operations and P&L workflows from its exports, add the rules and charts it was promised, load the history one export at a time, and prove rows and revenue against the X-Ray. Use after pains-hotels, or to install or configure fbmcp for a hotel.
---

# Setup: hotels

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/setup.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the first
one step by step. Which workflow to start from, and what to change in it, is in [workflows.md](workflows.md). The result is a working
portal and `setup.json` with `"sector": "hotels"`.

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## For hotels

- **Load the booking exports one file per run, oldest first.** Bookings change between exports. Two exports in one run make one booking
  count twice.
- Pace needs those daily versions. It can look back only as far as the days that were loaded one by one.
- After the load, check three figures with the revenue manager for one finished month and one property: rooms sold, room revenue and
  occupancy, against the hotel system's own report. A difference is usually VAT, breakfast, or out-of-order rooms.
- A booking that vanishes from the export stays in the portal. If the X-Ray found this, look at how the client marks cancellations before
  you show a cancellation rate.
- Good and bad colours follow limits in the portal's detection settings (occupancy, GOP margin, cancellation rate). Set them to the
  client's words.

## Done when

The client signed off, `accepted` is set, and `check.py folder <client>` says `ok`.
