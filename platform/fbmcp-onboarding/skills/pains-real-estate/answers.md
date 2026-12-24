# Answers: real estate

The usual problems and what answers them. The fields are the names in `xray.json`. Check each one there: no field, no promise.
Limits in brackets are examples, to be replaced by the client's own.

| The client says | Kind | Fields | How |
|---|---|---|---|
| What are homes like this sold for? | `chart` | `price`, `property_type_name`, `town` | Median and spread by type and area. It is not a valuation |
| Which areas are rising? | `chart` | `price`, `district` | Median by area over time, with the number of sales |
| Are fewer homes sold? | `condition` | `@time` | Months with under [0.8] times the sales of a year before, counted |
| What do quick resales bring? | `duration` | `price`, `property_key` | From one sale of a home to the next within [366 days], with the change in price. Shown by area, never by address |
| New homes against old ones | `chart` | `price`, `new_build_label` | Median of each |
| The market report takes days | `report` | `price`, `district` | List its figures, and mark which ones we have |
| Two bookings for the same nights | `houses` | | My houses refuses a booking that overlaps another |
| Repairs are forgotten | `houses` | | Tasks with a date, also repeating ones. Overdue ones are on Home |
| What did each house earn? | `houses` | | Income after costs, per house and month |
| What is my house worth? | not answered | | Only what others were sold for |
| Our listings and buyers | not answered | | No dashboard for them |
| Bring in bookings from the rental sites | not answered | | Bookings are entered by hand |
