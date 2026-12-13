---
name: fbmcp-my-houses
description: Answer questions about the user's own houses kept in fbmcp - which houses they have, bookings and occupancy, income and costs from the ledger, open or overdue maintenance, and how a house compares with its local market. Use when asked how my houses are doing, what a house earned or cost, what maintenance is due, or whether a house is worth more than it was bought for. Reads through the fbmcp-houses MCP server (read-only) and, for the market, the fbmcp-real-estate server.
---

# My houses

The `fbmcp-houses` MCP server reads the signed-in user's own houses from fbmcp-crud. It only reads: it cannot add,
change or delete anything. If the user wants to change a house, a booking or a ledger entry, tell them to do it in
daph's **My houses** screens.

It sees only the user's own houses. A house id that is not theirs is "not found".

## 1. Start from the list

Call `list_houses` and use its ids for everything else. Match the user's words ("the flat in Brighton") to a house by
its name or address; ask when two fit. `archived=true` also lists houses they no longer manage.

## 2. Numbers come from the summaries

| Question | Tool |
|---|---|
| How all my houses are doing | `portfolio_summary` |
| How one house is doing, and its market value context | `house_summary` |
| Who stays when, and at what price | `list_bookings` with `from`/`to` |
| What came in and went out | `list_ledger` with `from`/`to` |
| What needs doing | `list_maintenance` with `openOnly=true` |

- Quote the summaries' numbers as they are. fbmcp-crud counts revenue as confirmed bookings plus ledger income, and
  costs from the ledger; do not recompute them your own way.
- When you add up rows yourself (the ledger of one quarter), say so and list what you added.
- Days are `yyyy-MM-dd`, both ends included.

## 3. Against the market

`house_summary` may carry market context from the sales data. For more, use the `fbmcp-property-market` skill with
the `fbmcp-real-estate` server: sales of the same property type in the same postcode district over the last 12 months,
median and spread.

## 4. Answer

- Lead with the answer ("Sea View made £4,120 in March after costs; 22 of 31 nights booked").
- Overdue maintenance first when the user asks what needs attention.
- Never show other people's personal details beyond what the user's own records hold (a guest's name only if the user
  asks about that booking).
