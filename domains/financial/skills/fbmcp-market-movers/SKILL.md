---
name: fbmcp-market-movers
description: Answer questions about financial time series in fbmcp - price trends, biggest movers, returns between dates, volume by symbol, volatility and unusual trading days - for equities, crypto klines, trading flows or ledgers. Use when asked which symbols moved most, how a price changed, where volume went, or whether a day was unusual. Reads through the fbmcp-financial MCP server (fbmcp-query, financial domain). Gives data, not investment advice.
---

# Market movers from fbmcp

You read financial data through the `fbmcp-financial` MCP server. It is fbmcp-query's financial endpoint: it sees only
financial workflows, and the user's own roles apply.

**Data, not advice.** Describe what the data shows. Never recommend buying, selling or holding anything, and never
predict prices.

## 1. Find the data

Call `list_workflows`. Typical datasets:

- **OHLCV bars** (shape `measurements`): one row per symbol and time, with `open`, `high`, `low`, `close`, `volume`,
  and sometimes `return_pct` or `spread`. `symbol` is the dimension.
- **Unusual trading**: a rule finds when volume was far above the symbol's own usual (`list_rules`, then `rule_results`).
- **Ledgers**: entries with amounts and accounts.

Say the currency when a field or the dataset names one.

## 2. Aggregate correctly

| Field kind | Over time | Across symbols |
|---|---|---|
| Prices (`open`, `close`, `high`, `low`) | `last` for the period's close, `first` for its open, `max`/`min` for high/low | never add prices |
| Volumes and amounts | `sum` | `sum` |
| Returns | compute from first and last close of the range; never add daily returns | compare per symbol |

With `query_analytics`:

- Closing price per day: `groupByJson` `[{"field":"symbol"},{"field":"@time","bucket":"day"}]`, `metricsJson`
  `[{"field":"close","agg":"last"}]`.
- Biggest movers over a range: per `symbol`, metrics `close` with `first` and `last`; the move is
  `(last - first) / first`. Do this division yourself and show both prices.
- Volume by symbol: `[{"field":"volume","agg":"sum"}]` grouped by `symbol`, sorted descending.

## 3. Unusual days

1. Get the daily series (volume, or high minus low as the day's range) for the symbol.
2. Get its spread: `query_analytics` with `p10`, `p50`, `p90` over the same rows, or `measure_stats`.
3. A day above the 90th percentile is unusual; say by how much, and which other symbols moved that day.

## 4. Answer

- Lead with the answer ("BTCUSDT moved most: +12.4%, from 41,200 to 46,300").
- Give a small table per symbol: first, last, change, volume.
- State the range the tools resolved and the workflow used.
- A gap in the series is missing data, not a zero.
