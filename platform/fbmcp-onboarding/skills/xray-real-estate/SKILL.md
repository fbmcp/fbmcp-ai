---
name: xray-real-estate
description: X-Ray the data and infrastructure of a real estate client before installing fbmcp - profile its sales records (price, date, type, area, tenure) without reading addresses or names, find what is wrong, check the host, see whether My houses suits owners who rent out homes, and show what the dashboards can fill. Use at the first visit to an agency, investor, developer or owner, or for an X-Ray or fit check of property data.
---

# X-Ray: real estate

You find out which of two things the client needs: the market (sales records), their own houses, or both.

Read `${CLAUDE_PLUGIN_ROOT}/shared/method/xray.md` and `${CLAUDE_PLUGIN_ROOT}/shared/method/privacy.md` first, and follow the
first one step by step. This page adds what is special about real estate. The result is `xray.json` in the client folder, with
`"sector": "real-estate"`. The figures and the fields they need are in [fit.json](fit.json).

Those pages and their commands write the plugin's folder as `CLAUDE_PLUGIN_ROOT`. It is not set in the shell: put `${CLAUDE_PLUGIN_ROOT}` in its place.

## Two parts

| Part | For | Data |
|---|---|---|
| **Analytics** | agencies, investors, developers | Completed sales, from an export or a public register |
| **My houses** | owners who rent out homes | Nothing to read: people enter houses, bookings, repairs, income and costs in the portal |

For My houses, the X-Ray is a list of what the owner keeps today: how many houses and bookings a year, where from, and who would type them in.
At most 500 houses per user, and each user sees only their own. Put it into `sources` with what they use today. When there is no sales data
at all, still write one dataset with the role `none` for the list they keep, so that the fit says "no" to the market figures.

Listings, viewings and customers of an agency do not fit. Say so on the first day.

## What to ask for

- The sales the client closed, or the sales register they buy or download.
- What names a home across two sales: a register number is best.
- A public register may be all they need. Check its licence, and what it asks you to write under a chart.

## Names

`tx_id`, `price`, `ts` (the sale's day), `property_type_name`, `tenure_name`, `new_build_label`, `county`, `district`, `town`, `postcode_district`,
`property_key`. Prices per area need `floor_area`; it is not on the dashboard, but a chart can use it.

## Run the profiler

```bash
python3 profile_data.py <sales files> --time "<Date>" --key "<Sale no>" --sum "<Price>" --personal "<Address>,<Buyer>,<Seller>" --out profile.json --samples samples
```

## Traps

- **An address is personal data**, and so are buyer, seller and the full postcode of a single house. Keep the area, leave out the street.
- **Which date?** Agreed, signed or registered? They can be months apart, and a register's newest months are never complete.
- **Not a market sale**: gifts, sales inside a family, repossessions, whole portfolios. Is there a mark for them? They bend the median.
- **Codes** such as `D`, `S`, `T`: get the list of what each one means.
- **The price**: with tax and costs, or without? One currency?
- **Corrections**: does a register send changed or deleted sales again? Then the key is needed, and a deletion must be visible.
- **Area names** change and are written in different ways: `spelled_differently`.
- **Small areas**: a median of three sales says nothing, and can point to one home.

## Done when

`check.py ready pains <client>` says `ready`, and the operator has heard the summary. Next: `pains-real-estate`.
