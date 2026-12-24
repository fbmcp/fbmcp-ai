# Workflows: hotels

Start from the workflow of the sector that the portal or the release already has (`list_workflows`, `get_workflow`; in a source checkout,
`fbmcp-workflows/hotels/`). Change only what the table says.

| Dataset role | Start from | Key |
|---|---|---|
| `transactions` | `hotel-bookings` | `booking_id`, or `["property_id", "booking_id"]` when properties number on their own |
| `operations` | `hotel-daily-operations` | `["property_id", "@time"]` |
| `pnl` | `hotel-pnl-monthly` | `["property_id", "@time"]` |

All three share `dataset.dashboard.title` and `preset` `hotels`, so they make one workspace.

## What to change

| Part | Bookings | Daily operations | P&L |
|---|---|---|---|
| Time | the arrival column, named twice: `ts=Arrival,arrival_date=Arrival` | the day | the month, `time_format` `%Y-%m` when it is written so |
| `dedupe` | true | true | true: months are corrected |
| Currency | `unit` of each amount, `dashboard.currency` | the same | the same |
| Rules | none | `quiet-period`, with the client's limits | `loss-months` |

## Fields the client does not have

Work them out in `derive`, and give them a role in `dataset.fields`. They do not go into `report.attributes`:

| Field | From |
|---|---|
| `nights` | `{"name": "nights", "dateDiffDays": {"from": "arrival_date", "to": "departure_date"}}` |
| `lead_time` | `{"name": "lead_time", "dateDiffDays": {"from": "booking_date", "to": "arrival_date"}}` |
| `lead_time_band` | `buckets` on `lead_time`, as shipped |
| `is_canceled` | `{"name": "is_canceled", "fromAttr": "reservation_status", "map": {"Cancelled": "1"}, "fallback": "0"}`, with every status that means cancelled |
| `occupancy` | `{"name": "occupancy", "expr": "rooms_sold / rooms_available"}` |
| `adr` | `room_revenue / rooms_sold`, or `room_revenue / nights` for bookings |
| `revpar` | `room_revenue / rooms_available` |
| `gop_margin` | `gop / total_revenue` |

`nights` and `lead_time` need `date_order` when the dates are written like `02/11/2026`, and they come before the fields that use them. An XML
export must have them itself: without them, leave out the booking's ADR too, and say so.

**Rates are fractions.** The portal expects 40% occupancy as `0.4`, and so do the limits of `quiet-period`. When the export writes `40` or `40%`, work the
rate out from its parts as above, and leave the export's own column out. The same goes for `gop_margin`.

A property without a column of its own: take it from the file name (`fromFile`), when every property has its own file.

## Exports of hotel systems

- **XML:** `extract.kind` `file`, `parse.parser` `xml`, `record_path` from the profile, and `inherit` when a stay's night needs the fields of
  its booking.
- **Excel:** `extract.kind` `xlsx` with `sheets`, and `skipRows` for title rows.
- **`1.050,50 €`:** `parse.decimal` `,`.
