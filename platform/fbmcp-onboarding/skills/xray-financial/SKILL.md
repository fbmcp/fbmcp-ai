---
name: xray-financial
description: X-Ray the market data and infrastructure of a financial client before installing fbmcp - profile its price and volume files or database (open, high, low, close, volume per symbol), check symbols, time zones, gaps and adjusted prices, check the host, and say plainly when the client's data (accounts, payments, ledgers) does not fit. Use at the first visit to a trading, investment or market data client, or for an X-Ray or fit check of financial data.
---

# X-Ray: financial data

You find out whether the client's data is what the financial workspace shows: prices and volumes per symbol over time.

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/xray.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the
first one step by step. This page adds what is special about financial data. The result is `xray.json` in the client folder, with
`"sector": "financial"`. The figures and the fields they need are in [fit.json](fit.json).

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## Does it fit? Ask first

The financial dashboard shows **one kind of data**: a row per symbol and time with open, high, low, close and volume.

| The client has | Then |
|---|---|
| Prices per symbol: stocks, funds, currencies, crypto, commodities, energy | Go on |
| Single trades or ticks | Partly: ask whether their system can export bars (a minute, an hour, a day) |
| A bank's or shop's payment terminals and their logs | It is a fleet: use `xray-monitoring` |
| Accounting, invoices, ledgers, payments, customer accounts | It does not fit. Say so today, before more work is done |

When it does not fit, still write `xray.json`: give those datasets the role `none`, so the report can say why.

## Names

`symbol`, `interval`, `open`, `high`, `low`, `close`, `volume`, `quote_volume` (turnover in money), `trades`, `return_pct`, `spread`. The last two can
be worked out: put them in `derived`.

## Run the profiler

```bash
python3 profile_data.py <price files> --one-dataset bars --key "<Symbol>,<Time>" --sum "<Volume>" --out profile.json --samples samples
```

With one file per symbol, the symbol is only in the file's name: write `column` as "file name". Without a symbol column the key cannot be
checked over all files; profile one symbol's files with `--key "<Time>"`.

## Traps

- **No header row** is normal: columns come out as `c0`, `c1`. Get the order from the source's documentation, never from the look of the numbers.
- **Time zone, and which end of the bar?** Is 10:00 the start or the end of the hour? The exchange's time or UTC?
- **Adjusted or not?** Splits and dividends make a jump that is no jump. Ask which price it is, and whether old rows change when a split comes.
  If they do, `dedupe` with the key is needed.
- **Missing days**: weekends and holidays are right for stocks, and wrong for crypto.
- **The last bar** may be unfinished when the export is made. The next export corrects it.
- **Symbols change** names, and the same letters mean another company at another exchange.
- **Currency**: one per workflow. Files in different currencies need a workflow each, or a dimension.
- **May the data be shown?** Market data comes with a licence. Ask whether it allows showing it to all the portal's users.

## Done when

`check.py ready pains <client>` says `ready`, and the operator has heard the summary. Next: `pains-financial`.
