# Site surveys: data provenance

Site surveys bundle **no data**: no Guardian or settlement layouts, maps, item tables or coordinates. Clean-room per epic #182:
nothing here comes from SrvSurvey (code, assets, maps, location tables or text).

| What | Where it comes from |
|---|---|
| The site: name, body, position | The game's own `ApproachSettlement` journal event |
| The points, names and notes | Recorded by the commander at their own `Status.json` position, or imported from a file another commander exported |
| A settlement's `MarketID` and economy | The same event |
| The services that mark a port rather than a settlement | Compared against journals published by players; four service names, no data copied. See `docs/SITE_SURVEYS.md` |
| Planet radius (for distances) | `Status.json`, or the body's `Scan` |
| Point kinds, the 10 km limit from the site, count and length limits | EDNexus's own choices, not game values |

Which event names were checked, and which were not, is in [`docs/SITE_SURVEYS.md`](../../../../docs/SITE_SURVEYS.md).

If a bundled layout is ever added, its source and licence must be recorded here first.
