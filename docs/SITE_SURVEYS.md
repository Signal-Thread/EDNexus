# Site surveys

The Site Surveys card keeps a record of the Guardian sites and human settlements you visit: the site as
the game named it, the points you marked there, your notes, and a north-up map drawn from those points.

## What is recorded and what is bundled

**Everything on the card is recorded by a player. EDNexus bundles no site maps, layouts, item lists or
coordinates.**

| Shown | Source |
|---|---|
| Site name, body and position | Your game's journal, when you approach the site |
| A settlement's economy | Your game's journal, when it says |
| Points, their names and notes | You, at the position you were standing in |
| Points marked IMPORTED | Another commander's exported file |

Nothing is uploaded. Surveys are saved in `site-surveys.json` beside the settings, and leave your computer only
if you export one and share the file yourself.

## Using it

- Approaching a Guardian site opens its survey: a new one the first time, the same one on later visits. A visit
  made while EDNexus was closed is picked up at the next start if it is in the newest journal file.
- Approaching a settlement opens it too, but nothing is saved until you add a point or a note, so settlements you
  only fly past leave no record. The next place you approach replaces an unsaved one.
- When the game does not say whether a place is a settlement or a port, the card says so and the "⋯" menu has
  **Start a survey here**.
- The picker lists the latest visit first. With it focused, type the start of a name to jump to it.
- **Add point here** records where you are standing. It is disabled, and the card says why, when the game reports
  no surface position, when you are on another body, or when you are more than 10 km from the site.
- The map is centred on the position the game logged for the site (the cross). It zooms to fit the points; when
  you are far outside them you are drawn as a hollow arrow at the edge. Until the game has reported the planet's
  radius the map says "No scale yet".
- Export, import and delete are in the "⋯" menus. Deleting a survey is permanent; your next approach to the
  site starts a new one.

The card is on the first tab for existing users and on the On foot tab when that tab is created or reset.

## Which places count as settlements

The game writes the same `ApproachSettlement` event for settlements, planetary ports, Guardian and Thargoid sites
and tourist beacons, and it has no station type. EDNexus decides in this order:

| The event has | Treated as |
|---|---|
| A Guardian name | Guardian site |
| No `MarketID` (beacons), or a symbol such as `$Settlement_…` for a name (Thargoid sites) | Not surveyed |
| `StationServices` with `rearm`, `outfitting`, `shipyard` or `socialspace` | A port: not surveyed |
| Any other non-empty `StationServices` | Settlement |
| No `StationServices`, or an empty one | Unclear: offered, not opened |

**The layout is not reported.** The economy (Extraction, Agriculture and so on) is the only thing the event says
about the type of settlement, and that is what the card shows. Nothing in the event identifies the building layout,
so EDNexus does not guess it. Write it in the site notes if you know it.

## Survey files

An export is one site as JSON. It holds the site, its notes, and each point with its position, name, note and the
time it was recorded. It does not hold your commander name or when you visited.

```json
{
  "format": "ednexus-site-survey",
  "version": 1,
  "site": {
    "kind": "Settlement", "name": "…", "symbol": "…", "marketId": 1, "economy": "…", "system": "…", "systemAddress": 0, "body": "…",
    "latitude": 0.0, "longitude": 0.0, "planetRadius": 1500000, "note": "…"
  },
  "points": [
    { "id": "32 hex digits", "kind": "Obelisk", "name": "…", "note": "…",
      "latitude": 0.0, "longitude": 0.0, "recorded": "2026-12-01T12:00:00+00:00" }
  ]
}
```

The site kind is `Guardian` or `Settlement`; `marketId` and `economy` are only written for settlements. Point kinds
are `Area`, `Item`, `Obelisk`, `Console`, `DataPort`, `Supplies`, `Hazard` and `Other`; an unknown one is read as
`Other`.

A version of EDNexus from before settlements refuses a settlement file. It also cannot read a `site-surveys.json`
that holds one: it moves that file aside as `site-surveys.json.corrupt-…` and starts empty.

**Merging.** Importing a site you already have adds only the points you do not have, matched by `id`. Your
existing points are never changed or removed, and your site notes are kept (the file's are used only if yours are
empty). Two surveys are the same site when the body and the game's name symbol match, and the system address too
when both have one. Settlements that both have a `marketId` go by that instead of the name.

**Checks.** An imported file is not trusted. It is refused as a whole, with the reason, if it is over 2 MB, is not
a survey, comes from a newer format, holds more than 500 points (counting those you already have), has a text over
its limit (80 characters for a name, 500 for a point note, 2,000 for site notes), has a missing or out-of-range
coordinate or a `marketId` that is not positive, has points but no `planetRadius`, or has a point more than 10 km
from the site. Control and invisible formatting characters are removed
from text.

## What was checked against the game

**Settlements.** The rule was checked in December 2026 against journals that players have published on GitHub
(game versions 4.0 to 4.4, 2023 to 2026), using the `StationType` that `Docked` gives for the same `MarketID`. None
of that data is in EDNexus.

- 18 on-foot settlements (`OnFootSettlement`) with services listed: none listed a port service.
- 14 ports (`CraterPort`, `CraterOutpost`) with services listed: all listed `rearm` and `outfitting`.
- In those journals, game versions before 4.0.0.1700 listed no services for either. One event from 4.3.1.0 also had none, so
  this still happens.
- Two places listed an empty set of services. What they are is not known.
- The `MarketID` being absent for beacons and Guardian sites is documented by
  [EDDN](https://github.com/EDCD/EDDN/blob/master/schemas/approachsettlement-README.md); the event's fields are in
  the community [journal schemas](https://github.com/jixxed/ed-journal-schemas).
- **Not verified:** Frontier's own journal manual (v37) could not be opened, so it was not checked. Also unknown: what the event holds for a
  settlement that is powered down, abandoned or under attack; whether every small port lists a port service; and
  whether a `MarketID` ever changes. No run was made against the live game.

**Guardian sites.** No journal from a Guardian site visit of our own was available, so:

- **Seen only in published journals and EDDN's documentation:** a `Name` beginning `$Ancient` with an index
  (`$Ancient:#index=1;` for ruins, `$Ancient_Small_002:#index=1;` for a structure). Not every kind of site was seen. The rule is the one the Ram Tah card already
  uses (`RamTahTracker.IsGuardianSite`), which also accepts a localised name that says Guardian or Ancient Ruins.
- **Not verified:** whether the game repeats `ApproachSettlement` when you log in already at a site. If it does not,
  pick the site on the card; points can still be added.
- **Relied on elsewhere in EDNexus:** that `ApproachSettlement` carries `BodyName`, `Latitude`, `Longitude` and
  `SystemAddress` (the EDDN reporter sends them), and the `Status.json` position fields.
