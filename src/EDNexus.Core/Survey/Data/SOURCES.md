# Region surveys: data sources and terms

Where the Region Survey card (`RegionSurveyService`, issue #190) gets its systems, and what the game
knowledge behind boxel surveys rests on. Nothing in this folder is embedded, so this file does not ship.

Last reviewed: **2026-12-11**. Clean-room (epic #182): no code, data, maps or text were taken from
SrvSurvey or any other third-party tool.

## Sources

| # | Source | What we take from it | Licence / terms |
|---|---|---|---|
| 1 | Spansh `POST /api/systems/search` (through the shared `SpanshClient`, `SpanshClient.Region.cs`) | The systems in a region: `id64`, `name`, `x`/`y`/`z`, `distance`, `body_count`. A sphere is the `distance` filter plus `reference_system`; a boxel is a name-prefix filter (`"value": "<prefix>*"`). | **No licence or terms found** on spansh.co.uk (same position as the other Spansh lookups, see `../../Exobio/Data/SOURCES.md`). Fetched at runtime when the commander creates a survey, never bundled; the listing is cached on disk for 7 days. Spansh is credited on the card ("Systems from Spansh"). |
| 2 | Frontier Developments, Player Journal documentation | `FSDJump` / `CarrierJump` / `Location` (`StarSystem`, `SystemAddress`, `StarPos`) and `FSSAllBodiesFound` (`SystemName`, `SystemAddress`). | Game documentation, © Frontier. Field names only. |
| 3 | The game's procedural system names, as seen in play | Boxel identifiers (`Sector AB-C d11` for `Sector AB-C d11-102`), the number being omitted for boxel 0, and the mass-code letter a-h doubling the boxel edge from 10 ly. | Facts about the game, described in our own words; the parser (`BoxelName.cs`) is our own regex. |
| 4 | The maintainer's own journals (local, never committed) | Real event shapes; validation of the survey against real jumps. | Own play. |

## Spansh behaviour relied on (checked against the live API, 2026-12-11)

- `size` above 500 is silently replaced by the default 25, so pages are 500 at most.
- Only the first 10,000 results can be paged through (HTTP 400 beyond that); `count` stops at 10,000.
  `RegionSurveyService` lists at most 5,000 systems per survey and marks the survey truncated beyond that.
- A name value without `*` is a fuzzy match; with a trailing `*` it is a prefix match, which is what a
  boxel needs. Because a boxel-0 prefix (`Sector AB-C d`) also matches every other `d` boxel of the same
  cube, membership is re-checked locally with `BoxelName.Contains`.
- A name search still returns a `reference` object (Sol by default); only a sphere's reference is used
  as the survey centre. A boxel's centre is the mean of its systems' positions.
- An unknown reference system is HTTP 400 `Invalid request`, surfaced to the commander as a failed listing.

## What is not covered

- EDSM's `sphere-systems` is not used: it caps the radius at 100 ly and has no boxel query. Spansh covers both.
- Systems nobody has reported to Spansh are not listed, so a survey of unexplored space lists only the
  known systems; jumping into an unlisted system does not add it.
