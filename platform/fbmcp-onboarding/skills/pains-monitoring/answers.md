# Answers: monitoring

The usual problems and what answers them. The fields are the names in `xray.json`. Check each one there: no field, no promise.
Limits in brackets are examples, to be replaced by the client's own.

| The client says | Kind | Fields | How |
|---|---|---|---|
| We do not know how long terminals are down | `duration` | `terminal`, `state` | From the line that says down to the one that says up, per terminal, with the ones still down |
| We hear of outages from customers | `alert` | `terminal` | Terminals far above their usual day are on top of Home. Seen when the next logs arrive |
| Payments sometimes do not complete | `sequence` | `terminal`, `transaction_id`, `step` | Start, authorised, paid out. A missing step is a failure |
| The machine kept the money | `sequence` | `terminal`, `transaction_id`, `step` | The same, with the failed step shown for each case |
| The host does not answer | `duration` | `terminal`, `step` | From the question to the answer, within [2 minutes] |
| A terminal is on, but nobody uses it | `sequence` | `terminal`, `step` | From one customer to the next, over [1 hour], with no outage between |
| The same fault comes back after a visit | `duration` | `terminal`, `fault_class` | From one fault to the next of its kind within [7 days] |
| Which terminals are the worst? | `chart` | `terminal` | Events per terminal, against the period before |
| Which part fails most? | `chart` | `area` or `fault_class` | Events by part and by kind |
| Is the new version better? | `chart` | `fault_class` | Two periods next to each other. By version only when a log holds it |
| The weekly fleet report takes a day | `report` | `terminal`, `fault_class` | The portal's report, as Word or PDF |
| Call me when one goes down | not answered | | Logs are read after they were collected, and the suite sends no messages |
