---
name: xray-hotels
description: X-Ray a hotel's or hotel group's data and infrastructure before installing fbmcp - profile the exports of its hotel system (bookings, daily operations, monthly P&L) without reading guest data, find what is wrong with them, check the host, and show which figures (occupancy, ADR, RevPAR, GOP, cancellations, pace) its data can fill. Use at the first visit to a hotel client, or when asked for an X-Ray, data audit or fit check of a hotel.
---

# X-Ray: hotels

You find out what a hotel already exports, and what fbmcp can show from it.

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/xray.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the
first one step by step. This page adds what is special about hotels. The result is `xray.json` in the client folder, with
`"sector": "hotels"`. The figures and the fields they need are in [fit.json](fit.json).

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## The hotel changes nothing

We read the exports the hotel already makes, as they are: CSV, Excel or XML, normally once a day. Do not ask the hotel to change an
export, buy an interface, or give access to its hotel system. If an export is hard to read, that is ours to solve, or a "partly" in the
fit. You may ask whether another export exists.

## What to ask for

| Export | Role | One row is | Look for |
|---|---|---|---|
| Reservations, booking list | `transactions` | a booking, or one night of it | booking number, arrival, departure, made on, status, channel, segment, room type, amounts |
| Manager's report, daily statistics | `operations` | a property and day | rooms available, rooms sold, arrivals, departures, no-shows, room revenue |
| Monthly accounts (USALI) | `pnl` | a property and month | revenue by department, costs, GOP |

Ask for the bookings of **two days in a row**. Ask also: how many rooms has each property, and how many are out of order now? Without
rooms available there is no occupancy and no RevPAR.

## Names

- `transactions`: `booking_id`, `property_id`, `booking_date`, `arrival_date`, `departure_date`, `nights`, `guests`, `lead_time`,
  `distribution_channel`, `market_segment`, `country`, `meal`, `deposit_type`, `customer_type`, `reservation_status`, `is_canceled`, `adr`,
  `room_revenue`, `fb_revenue`, `other_revenue`, `total_revenue`
- `operations`: `property_id`, `date`, `rooms_available`, `rooms_sold`, `occupancy`, `arrivals`, `departures`, `new_bookings`,
  `cancellations`, `no_shows`, `room_revenue`, `fb_revenue`, `total_revenue`, `adr`, `revpar`
- `pnl`: `property_id`, `month`, `rooms_available`, `rooms_sold`, `rev_rooms`, `rev_fb`, `rev_other_operated`, `total_revenue`, the `exp_...`
  costs, `total_departmental_profit`, `gop`, `gop_margin`, `ebitda`, `net_operating_income`

## Run the profiler for bookings

```bash
python3 profile_data.py <bookings folder> --time "<Arrival>" --key "<Booking no>" --sum "<Room revenue>" --out profile-bookings.json --samples samples
```

## Traps

- **One row per booking, or per night?** `key_not_unique` shows it. Per night, the amounts are per night too. Per booking, a stay counts
  on its arrival day. Write it in `about`.
- **Bookings come again every day**, changed or not. So `dedupe` is true and the key is the booking number, with the property when two
  properties number on their own.
- **Is a cancelled booking still in the export**, with its status? If it just disappears, there is no cancellation rate, and the booking
  stays in the portal as if it were alive. This is the most important question about a booking export.
- **Which date?** Arrival is the time of a booking. Made-on is a second date.
- **Nights and lead time** are often not in the export. Put them in `derived`: nights from `arrival_date` and `departure_date`, lead time from
  `booking_date` and `arrival_date`. Not for an XML export, where setup cannot use the arrival for this.
- **What is in an amount?** With or without VAT, breakfast, commission? For the stay or per night? Which currency?
- **Is occupancy written `0.4`, `40` or `40%`?** Write it as the `unit`. The portal needs `0.4`, so setup works it out from the rooms.
- **The business day** ends at the night audit, not at midnight.
- **Decimal commas and code pages** are normal in hotel exports: `1.050,50 €`, `windows-1252`, `windows-1253`.
- **Guest names, e-mails, phones, passport numbers and remarks** are in most booking exports. Leave them out of the workflow. Country is
  enough for the figures.
- **Groups and blocks**: one row for forty rooms? Then a count of bookings is not a count of rooms.

## Done when

`check.py ready pains <client>` says `ready`, and the operator has heard the summary. Next: `pains-hotels`.
