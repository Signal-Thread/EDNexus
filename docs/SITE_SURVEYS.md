# Site surveys

The Site Surveys card keeps a record of each Guardian site you visit: the site as the game named it, the
points you marked there, your notes, and a north-up map drawn from those points.

## What is recorded and what is bundled

**Everything on the card is recorded by a player. EDNexus bundles no site maps, layouts, item lists or
coordinates.**

| Shown | Source |
|---|---|
| Site name, body and position | Your game's journal, when you approach the site |
| Points, their names and notes | You, at the position you were standing in |
| Points marked IMPORTED | Another commander's exported file |

Nothing is uploaded. Surveys are saved in `site-surveys.json` beside the settings, and leave your computer only
if you export one and share the file yourself.

## Using it

- Approaching a Guardian site opens its survey: a new one the first time, the same one on later visits. A visit
  made while EDNexus was closed is picked up at the next start if it is in the newest journal file.
- **Add point here** records where you are standing. It is disabled, and the card says why, when the game reports
  no surface position, when you are on another body, or when you are more than 10 km from the site.
- The map is centred on the position the game logged for the site (the cross). It zooms to fit the points; when
  you are far outside them you are drawn as a hollow arrow at the edge. Until the game has reported the planet's
  radius the map says "No scale yet".
- Export, import and delete are in the "⋯" menus. Deleting a survey is permanent; your next approach to the
  site starts a new one.

The card is on the first tab for existing users and on the On foot tab when that tab is created or reset.

## Survey files

An export is one site as JSON. It holds the site, its notes, and each point with its position, name, note and the
time it was recorded. It does not hold your commander name or when you visited.

```json
{
  "format": "ednexus-site-survey",
  "version": 1,
  "site": {
    "kind": "Guardian", "name": "…", "symbol": "…", "system": "…", "systemAddress": 0, "body": "…",
    "latitude": 0.0, "longitude": 0.0, "planetRadius": 1500000, "note": "…"
  },
  "points": [
    { "id": "32 hex digits", "kind": "Obelisk", "name": "…", "note": "…",
      "latitude": 0.0, "longitude": 0.0, "recorded": "2026-12-01T12:00:00+00:00" }
  ]
}
```

Point kinds are `Area`, `Item`, `Obelisk`, `Hazard` and `Other`; an unknown one is read as `Other`.

**Merging.** Importing a site you already have adds only the points you do not have, matched by `id`. Your
existing points are never changed or removed, and your site notes are kept (the file's are used only if yours are
empty). Two surveys are the same site when the body and the game's name symbol match, and the system address too
when both have one.

**Checks.** An imported file is not trusted. It is refused as a whole, with the reason, if it is over 2 MB, is not
a survey, comes from a newer format, holds more than 500 points (counting those you already have), has a text over
its limit (80 characters for a name, 500 for a point note, 2,000 for site notes), has a missing or out-of-range
coordinate, has points but no `planetRadius`, or has a point more than 10 km from the site. Control and invisible formatting characters are removed
from text.

## What was checked against the game

No journal from a Guardian site visit was available when this was written (December 2026), so:

- **Not verified:** that Guardian sites are logged as `ApproachSettlement` with a `Name` beginning `$Ancient`, that
  the symbol carries a per-body index, and the exact localised names. The rule is the one the Ram Tah card already
  uses (`RamTahTracker.IsGuardianSite`), which also accepts a localised name that says Guardian or Ancient Ruins.
- **Not verified:** whether the game repeats `ApproachSettlement` when you log in already at a site. If it does not,
  pick the site on the card; points can still be added.
- **Relied on elsewhere in EDNexus:** that `ApproachSettlement` carries `BodyName`, `Latitude`, `Longitude` and
  `SystemAddress` (the EDDN reporter sends them), and the `Status.json` position fields.
