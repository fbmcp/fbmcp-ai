# Workflows: real estate

Start from the workflow of the sector that the portal or the release already has (`list_workflows`, `get_workflow`; in a source checkout,
`fbmcp-workflows/real-estate/`). Change only what the table says.

| Use | Start from | Key |
|---|---|---|
| Sales | `real-estate-dubai-sales` | The sale's number, there `transaction_id` |
| Homes sold again | The rule below, in a workflow of its own | none: it has rules and no rows |

## What to change

| Part | How |
|---|---|
| `source` | The shipped workflow fetches the Dubai register through a plug. For a client's files, remove `source` and use `extract` with `kind` `file` |
| Columns | By header, or by position when there is none (`price=1`) |
| `parse.filter` | Keeps market sales only. The shipped one keeps `trans_group` `Sales`, without mortgages and gifts: use the client's own mark, or leave it out |
| `derive` `price_band` | Bands that fit the local prices, five to seven, and the same list in `dataset.order` |
| Codes such as `D` or `F` | Turn them into words with `derive` and `map`. Every code of the profile must be there; `fallback` shows the rest |
| `dashboard.slots` | `price`, `priceBand`, `propertyType`, `tenure`, `newBuild` and `category`: the client's column for each. Leave out what they do not have |
| `slots.geography` | From large to small, only areas that exist |
| `dashboard.currency`, `unit` | The currency |
| Address fields | Leave them out |

## The resale rule

It ties two sales of one home together with `by`. It needs something that names one home: the register's number for it, or else its
address (postcode, house number and flat number). A building's name is not enough. The Dubai register has no such column, so there is no
shipped workflow with this rule.

```json
{
  "name": "resale",
  "kind": "duration",
  "by": ["attrs.property_key"],
  "within": "8784h",
  "onRestart": "restart",
  "keepStepText": false,
  "steps": [
    { "name": "sale", "filter": { "attribute": "property_key", "regex": "." } },
    { "name": "next_sale", "filter": { "attribute": "property_key", "regex": "." } }
  ],
  "capture": [
    { "step": "sale", "attr": "price", "as": "first_price" },
    { "step": "next_sale", "attr": "price", "as": "next_price" },
    { "step": "sale", "attr": "district", "as": "district" }
  ],
  "display": {
    "question": "What happens when a home is resold within a year?",
    "caseOne": "resale",
    "caseMany": "resales",
    "splitBy": "district",
    "layout": "change",
    "minLength": "24h",
    "outcomes": { "completed": { "label": "Sold again" }, "timeout": { "hide": true }, "abandoned": { "hide": true } },
    "impact": { "label": "Price", "kind": "change", "field": "next_price", "from": "first_price", "unit": "AED" }
  }
}
```

- The rule goes in `rules.entries` of a workflow that reads the same files as the sales workflow and keeps no rows (`parse.filter` `none`).
- `property_key` and the captured columns must be in `report.attributes`.
- Leave out sales that are not market sales with a second condition in both steps (`and`).
- The rule shows the area, never the address: capture only the area and the prices.
- It needs the sales of one home in the order of time, so the files must be read together, sorted by date. With a register that sends
  corrections, tell the client that a corrected sale can count as a resale.
