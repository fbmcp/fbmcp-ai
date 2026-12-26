---
name: fbmcp-property-market
description: Answer questions about property sales in fbmcp - typical prices and their trend by area, property type, tenure and new build, number of sales, price ranges, and how one area compares with others. Use when asked what homes sell for, how prices changed, which areas sell most, or how a given house compares with its market. Reads through the fbmcp-real-estate MCP server (fbmcp-query, real-estate domain); for the user's own houses use the fbmcp-my-houses skill.
---

# The property market from fbmcp

You read sales data through the `fbmcp-real-estate` MCP server. It is fbmcp-query's real-estate endpoint: it sees
only real-estate workflows, and the user's own roles apply.

## 1. Find the data

Call `list_workflows`. A sales workflow (for example the Dubai register) has one row per sale:

- `price` (measure).
- Dimensions such as `property_type_name`, `tenure_name`, `new_build_label`, `town`, `district`, `county`,
  `postcode_district`, `price_band`.
- The address fields (house number, street) are `personal`: they show as `•••` and cannot be filtered on. Work at
  postcode district, district or town level.

A resale rule follows the same homes through repeat sales (`list_rules`, then `rule_results`): how many were sold again within a year and how the price changed. Never name an address.

## 2. Typical price, not average

Prices are skewed: a few expensive sales pull the mean up.

- Use the median: `query_analytics` with `[{"field":"price","agg":"p50","alias":"median"}]`. Say "median".
- Give the spread with `p10` and `p90` when the user asks what "a normal price" is.
- Use the mean only if the user asks for it, and call it the average, never "typical".

## 3. Common questions

| Question | Query |
|---|---|
| How prices changed | median price grouped by `{"field":"@time","bucket":"month"}`, with a filter for the area or type |
| Price per property type in an area | median grouped by `property_type_name`, filter `district` eq the area |
| Type by area | two groupBys: `district` and `property_type_name` |
| Which areas sell most | count grouped by `district` (or `town`), sorted descending |
| New builds against older homes | median grouped by `new_build_label` |

Compare a period with the one before it of the same length, or with the same months a year earlier, and say which.
Few sales make a median unstable: give the count next to every median, and say so below 30 sales.

## 4. One house against its market

When the user gives a house (type, area, price paid or asked), find sales of the same type in the same postcode
district over the last 12 months, and place the house between their p10, median and p90. If the user keeps their
houses in fbmcp-crud, the `fbmcp-my-houses` skill reads them.

## 5. Answer

- Lead with the number and what it is ("Median price: £412,000, from 1,284 sales").
- Name the workflow, the filters and the range the tools resolved.
