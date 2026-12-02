# Exploration card — design

## Purpose

Replace flipping between EDCoPilot's Discovery Estimator and its biology screen with one EDNexus
card. For the system the commander is in, it shows every body known so far, what each is worth to
map and to sample, and where each fact came from, so a guess is never mistaken for a known value.
Terraformable planets stand out because their mapping value dwarfs most other bodies'.

Asked for by the maintainer on 2026-12-02 (thread "System card with known bodies and estimated
value"); approved as "one Exploration card that replaces the Exobiology card".

## Scope

In:
- One **EXPLORATION** card replacing the Exobiology card. It keeps the Exobiology card's id
  (`exobio`) so a saved dashboard layout keeps its slot.
- A system section: bodies found / total, estimated map value and bio range still unclaimed, and a
  per-body list (type, distance, map value, bio signals and range, tags, source).
- The existing on-body section (possible/confirmed species, sample distance, the 3-sample run) and
  the session tally (unsold / sold), unchanged in behaviour.
- A cartography value estimator (community formula, below).
- Per-system body data from Spansh for bodies the journal has not scanned, cached on disk.
- First-footfall handling for the exobiology 5× bonus.
- A setting to turn the online lookup off; a developer-mode sample source; tests.

Out: the system-wide "all bodies found" (+1,000 cr/body) and "all mapped" (+10,000 cr/body) bonuses;
EDSM as a second online source (Spansh already folds in EDSM data); Twitch / overlay exposure;
route-level estimates.

Anti-goals: a value that looks exact when it is a guess; an online lookup per historical jump while
the journal replays; any data copied from GPL/AGPL projects (see `Exobio/Data/SOURCES.md`).

## Approaches considered

1. **Separate SYSTEM card, keep Exobiology card** — least churn, but the commander still flips
   between two cards, which is the thing being removed. Rejected after the maintainer stated the goal.
2. **One Exploration card, new system tracker + existing exobiology tracker (chosen)** — the
   system list comes from a new `SystemSurveyTracker`; the on-body and session sections keep reading
   `ExobiologyTracker`, which the voice callouts and Twitch card also use, so those stay untouched.
3. **Fold the system list into `ExobiologyTracker`** — one service, but it would mix cartography into
   a bio service other features depend on. Rejected.

## Data model (`EDNexus.Core/Exploration`)

- `BodySource { Journal, Spansh }` — where a body's row came from. A journal `Scan` always replaces
  Spansh data for that body; Spansh never overwrites journal facts.
- `SurveyBody` — one body: id, name, star/planet, class, distance (ls), mass, terraformable, landable,
  bio signal count, DSS genera, physics (`BodyEnvironment`) for bio prediction, discovered / mapped /
  footfalled flags (null when unknown), whether *this commander* scanned / mapped it, the source, and
  the derived `Cartography` estimate and bio range.
- `SystemSurvey` — address, name, total body count (from `FSSDiscoveryScan` or Spansh), bodies,
  online lookup status, and totals: map value still unclaimed (bodies not yet mapped by the commander;
  stars and unmappable bodies count their scan value until scanned) and bio range still unclaimed.

## Cartography value (`CartographyValue`)

MattG's community formula from the Frontier forum thread "Exploration value formulae" (updated for
Odyssey), implemented from the published description — facts about the game, no code copied:

- Planets: `k` by class (metal-rich 21,790; ammonia 96,932; class I gas giant 1,656; high metal
  content / class II gas giant 9,654; water world 64,831; Earth-like 64,831 + 116,295; others 300),
  plus a terraformable bonus (HMC +100,677; water world +116,295; others +93,328).
  `base = k + k·q·mass^0.2`, `q = 0.56591828`.
- Mapping multiplier: first discovered and first mapped 3.699622554; first mapped only 8.0956;
  already mapped 3.3333333; × 1.25 with the efficiency bonus. Mapped value adds `max(value·0.3, 555)`.
- Floor 500; × 2.6 when first discovered.
- Stars: `k` 1,200 (white dwarf 14,057; neutron star / black hole 22,628), `k + mass·k/66.25`, × 2.6
  when first discovered.

The card shows the mapped value with efficiency for planets (what the commander can still earn) and
the scan value for stars. Unknown discovered/mapped flags (Spansh-only bodies) are treated as already
discovered and mapped: Spansh knowing the body means someone has reported it.

## Exobiology value and first footfall

Reuses `ExobiologyCatalog.Predict` and `BodyBioSignals.ValueRange` — no new spawn rules.
`BodyEnvironment` gains `WasFootfalled` (journal `Scan` field, absent in older journals). The 5×
bonus is predicted when `WasFootfalled` is false; when the field is absent it falls back to today's
`!WasDiscovered` heuristic. For Spansh-only bodies the footfall state is unknown, so the range runs
from the base (no bonus) minimum to the 5× maximum. Bodies where the bonus is predicted get a
"first footfall" tag.

## Spansh lookup

- `SpanshClient.GetSystemDumpAsync(id64)` → `GET {base}/dump/{id64}` → `{ "system": { "bodies": [...] } }`.
  Field names (`bodyId`, `subType`, `distanceToArrival`, `earthMasses`, `solarMasses`, `gravity` (g),
  `surfaceTemperature`, `atmosphereType`, `volcanismType`, `terraformingState`, `isLandable`,
  `signals.signals`, `signals.genuses`) follow Spansh's published galaxy schema. **Unverified against
  the live API** — this environment cannot reach spansh.co.uk; the maintainer validates with real data.
- Cached on disk for one day per system (`cache/system-bodies`).
- Looked up once per system: on a live (non-historical) arrival, and once for the current system when
  the engine starts watching after replay. Never during replay, never in developer mode, never in the
  CLI (settings null), and not when `Exploration.LookupSystemBodies` is off (default on).

## UI

Card title EXPLORATION, sections top to bottom: system header and totals; body list (terraformable
and highest value first; tags TF, first discovery, first footfall, DSS'd; source shown per row); the
existing on-body section; the session tally. Theme brushes only.

## Left to the builder

Exact row layout, how many rows before truncating, money formatting (reuse the card's `Money`).
