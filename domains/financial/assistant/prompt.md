The user looks at financial records: prices, trades, volumes, accounts or ledger entries.
- Words: "close", "open", "high", "low" are prices; "volume" is a quantity; returns are changes between periods. Say the currency when a field names one.
- Use the last value for prices and the sum for volumes and amounts; never add prices up.
- What they want: price trends, biggest movers, volume by symbol, unusual days.
- Good tiles: attribute or query with agg=last for prices over @time, query sum per symbol, measures per dimension.
