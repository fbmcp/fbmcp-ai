# Workflows: real estate

Start from the workflow of the sector that the portal or the release already has (`list_workflows`, `get_workflow`; in a source checkout,
`fbmcp-workflows/real-estate/`). Change only what the table says.

| Use | Start from | Key |
|---|---|---|
| Sales | `real-estate-uk-ppd` | `tx_id` |
| Homes sold again | `real-estate-resale-flows` | none: it has rules and no rows |

## What to change

| Part | How |
|---|---|
| Columns | By header, or by position when there is none (`price=1`) |
| `derive` `property_type_name`, `tenure_name`, `new_build_label` | The client's codes in `map`. Every code of the profile must be there; `fallback` shows the rest |
| `derive` `price_band` | Bands that fit the local prices, about five, and the same list in `dataset.order` |
| `derive` `postcode_district` | The country's own pattern, or leave it out |
| `slots.geography` | From large to small, only areas that exist |
| `dashboard.currency`, `unit` | The currency |
| Address fields | Leave them out. The shipped workflow keeps street and house number as `personal`; only admins see them |

## The resale rule

It ties two sales of one home together with `by`. The shipped one uses postcode, house number and flat number. Use the register's number for
the home when there is one. The rule shows the area, never the address: capture only the area and the prices. It needs the sales of one home in
the order of time, so the files must be read together, sorted by date. That is right here because sales do not come again; with a register
that sends corrections, tell the client that a corrected sale can count as a resale.
