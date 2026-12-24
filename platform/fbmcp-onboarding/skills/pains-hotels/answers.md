# Answers: hotels

The usual problems and what answers them. The fields are the names in `xray.json`. Check each one there: no field, no promise.
Limits in brackets are examples, to be replaced by the client's own.

| The client says | Kind | Fields | How |
|---|---|---|---|
| We notice quiet weeks too late | `condition` | `occupancy`, `property_id` | From a day under [40%] until a day over [70%], per property, with the room revenue of the same dates a year before |
| Which months lost money? | `condition` | `gop`, `property_id` | Months in a row with GOP under 0 |
| Cancellations are eating us | `chart` | `is_canceled`, `distribution_channel` | Cancellation rate by channel; the same by lead time |
| Cancellations jump and nobody says so | `condition` | `cancellations`, `property_id` | Days over [2] times the usual |
| Which channel brings the money? | `chart` | `total_revenue`, `distribution_channel` | Revenue by channel, next to its cancellation rate. Commission is only in it when the export has it |
| Is next month filling as last year? | `chart` | `booking_id`, `is_canceled` | Pace: bookings held now against an earlier day. Needs daily exports from then |
| Too many no-shows | `condition` | `no_shows`, `property_id` | Days with more than [3] |
| Which property does better? | `chart` | `occupancy` or `gop`, `property_id` | One figure per property. Rates, not totals |
| A cost runs away | `condition` | the `exp_...` field, `property_id` | Months over [1.2] times the same month last year |
| The monthly report takes a day | `report` | the P&L fields | List every figure of their report, and mark which ones we have |
| The owner always asks something new | `assistant` | any | Needs AI mode |
| Results against budget | not answered | | No page for budgets |
| What price should we charge? | not answered | | The suite shows what happened |
