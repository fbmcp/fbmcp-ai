# Answers: financial data

The usual problems and what answers them. The fields are the names in `xray.json`. Check each one there: no field, no promise.
Limits in brackets are examples, to be replaced by the client's own.

| The client says | Kind | Fields | How |
|---|---|---|---|
| We miss days with unusual trading | `condition` | `volume` or `trades`, `symbol` | From over [3] times the usual until under [1.5] times. Usual is the median of the [30] days before |
| Which symbols moved most? | `chart` | `symbol`, `open`, `close` | Biggest movers over a period |
| When did it fall by more than 5% in a day? | `condition` | `return_pct`, `symbol` | Days under [-5] |
| When is there enough volume? | `chart` | `volume`, `symbol` | Volume by hour and weekday |
| How wide are the swings? | `chart` | `spread`, `symbol` | High minus low, over time |
| Long quiet periods | `condition` | `volume`, `symbol` | Days under [0.5] times the usual |
| The weekly market report takes hours | `report` | `close`, `volume` | List its figures, and mark which ones we have |
| A quick question about last year | `assistant` | `close`, `symbol` | Needs AI mode. It gives data, not advice |
| A day is missing and nobody noticed | partly: `chart` | `symbol`, `volume` | Days without data show as gaps. Nothing sends a message |
| What will it do next? | not answered | | No forecasts |
| Our positions and profit | not answered | | No portfolio data |
| Our books and invoices | not answered | | No dashboard for ledgers |
