---
name: fbmcp-hotel-kpis
description: Answer hotel performance questions from fbmcp data - occupancy, ADR, RevPAR, revenue, GOP, booking pace, channels, cancellations - for one property or the portfolio, over any period, with the numbers traced to the fields they came from. Use when asked how hotels are doing, to compare properties or months, to explain a drop in occupancy or revenue, or for a hotel KPI summary. Reads through the fbmcp-hotels MCP server (fbmcp-query, hotels domain).
---

# Hotel KPIs from fbmcp

You read hotel data through the `fbmcp-hotels` MCP server. It is fbmcp-query's hotels endpoint: it sees only hotel
workflows, and the user's own roles apply. Every number you give must come from a tool answer. Never invent rooms
available, room counts or rates.

## 1. Find the data

Call `list_workflows` first. Read each workflow's `dataset`:

- **Bookings** (shape `events`, key like `booking_id`): one row per booking. Typical fields: `nights`, `adr`,
  `room_revenue`, `total_revenue`, `is_canceled`, `lead_time`, `distribution_channel`, `market_segment`, `country`,
  `property_id`.
- **Monthly P&L** (shape `measurements`, a `time` field like `month`): one row per property and month. Typical fields:
  `rooms_available`, `rooms_sold`, `occupancy`, `adr`, `revpar`, `total_revenue`, `gop`, `gop_margin`, `ebitda`.
- **Daily operations** (shape `measurements`): one row per property and day, with occupancy and revenue.
- **Rules**: "When were we quiet?" and "Which months lost money?" are answered already (`list_rules`, then
  `rule_results`). Use the rule's answer instead of working it out again.

Use the field names the dataset gives, not the typical ones above. If two workflows could answer, say which you used.

## 2. Compute the KPIs the safe way

| KPI | Definition | Where it comes from |
|---|---|---|
| Occupancy | rooms sold / rooms available | P&L `occupancy`, or `sum(rooms_sold) / sum(rooms_available)` |
| ADR | room revenue / rooms sold | P&L `adr`, or `sum(room_revenue) / sum(nights)` over bookings that were not cancelled (one room per booking) |
| RevPAR | room revenue / rooms available | P&L `revpar`; never from bookings alone (they do not know rooms available) |
| Cancellation rate | cancelled / booked | `avg(is_canceled)` over bookings |
| Lead time | days from booking to arrival | `p50(lead_time)`, not the mean |
| GOP margin | GOP / total revenue | P&L `gop_margin`, or `sum(gop) / sum(total_revenue)` |

- **Ratios do not add up.** For several months or properties, add the parts and divide again. Never average
  percentages.
- Use `query_analytics` for sums and ratios' parts: `metricsJson` such as
  `[{"field":"rooms_sold","agg":"sum"},{"field":"rooms_available","agg":"sum"}]`, grouped by `property_id` or by
  `{"field":"@time","bucket":"month"}`.
- Use `measure_stats` for one measure per value of one dimension (ADR per channel).
- **Pace** (bookings on the books for future stay days, against the same point earlier) comes from
  `measures_as_of` on the bookings workflow, whose dataset has `dedupe` true: the arrival days as `from`..`to`
  (a booking counts once, on its arrival day; its nights are not spread over the stay), once
  with `asOf` now and once with `asOf` the comparison time (for example 30 days earlier, or the same date last
  year). With `measure` `is_canceled`, `n` is the bookings and `n - sum` the ones not cancelled at that time;
  `room_revenue` gives revenue on the books. A booking cancelled later still counts at the earlier time, as it
  did then.
- Leave `range` empty for P&L workflows when the question covers all their months.

## 3. Compare

Always compare with something: the previous period of the same length, the same month last year, or the other
properties. Say which. A month with fewer days is not a worse month; compare rates, not totals.

## 4. Answer

- Lead with the answer in one sentence ("Occupancy fell from 81% to 74%, mostly at property H2").
- Then a small table: the KPI, this period, the comparison, the change.
- Name the workflow and the fields you used, and the range the tools resolved.
- Say what the data cannot answer (for example RevPAR when no workflow has rooms available).
