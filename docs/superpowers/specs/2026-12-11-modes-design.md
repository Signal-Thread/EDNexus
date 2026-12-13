# Modes: activity-based workspaces that switch automatically

Date: 2026-12-11 · Status: draft for approval

## Why

The dashboard has grown to about 25 cards, and most of them sit around while they have nothing to say
about what the commander is doing. Workspaces (tabs) already let a commander split cards across
pages, but they have to set the tabs up and click between them by hand. **Modes** ship that split
ready-made, one page per activity, and can follow the game: they switch to the right page when an
activity starts and switch back when it ends.

Success: a commander who turns modes on sees a short, relevant set of cards for what they are
doing, and almost never has to click a tab mid-activity.

## Related issues and scope change (2026-12-11)

While planning we found that workspaces exist only in the saved settings: the app has **no tab
strip**. The commander chose to build the whole thing. This work therefore also delivers:

- **#196 Workspace UI:** a tab strip under the header; create / rename / delete / reorder (left and
  right) through the tab's context menu; Ctrl+1..9 switches tabs; a "Cards on this tab" picker
  (membership checkboxes for every card); an accessible name on each tab.
- **#199:** the opt-in auto-switch half (modes replace "auto-switch on a chosen event"). Badges on
  tabs are **not** part of this work and stay open in #199.
- **#201:** the per-tab reset (mode tabs reset to their curated cards). The first-run default set
  for fresh installs and the one-time "what moved" note stay open in #201.

## Goals

- Named modes: **Combat, Trading, Colonisation/Hauling, Exploration**, plus **Mining, Exobiology,
  On foot, Carrier ops**.
- Each mode is a workspace tab with a curated starting set of cards.
- Optional auto-switch: game events select a mode's tab. After about a minute without that mode's
  signals, the app returns to the tab the commander was on before.
- **Reset a mode's cards** back to its curated set.
- Driven only by journal/Status data, like the rest of the app.

## Non-goals (v1)

- User-editable trigger rules (choosing your own events). The rules are fixed in code.
- Filtering cards within one dashboard. A mode is a separate tab (approach A).
- Plugin-defined modes or plugin cards in curated sets.
- Overlay or voice behaviour tied to modes.

## Anti-goals (failure even if it "works")

- Auto-switch **fights the commander**: they pick a tab and the app yanks them away moments later.
- An update **reshuffles an existing user's tabs** without being asked.
- **Flapping**: bouncing between tabs during a fight, or on every market transaction.
- Switching while the commander is dragging a card or renaming a tab.

## Approaches considered

| | Approach | Trade-off | Verdict |
|---|---|---|---|
| **A** | **Mode = workspace tab + switch rules** | Reuses `Workspace`, per-tab arrangement, persistence and tab UI. Each mode's page is arranged independently. | **Chosen** by the commander |
| B | Mode = filter over one dashboard (hide or collapse cards outside the mode) | One layout to maintain, but it can't order or size cards differently per mode, and it adds a second visibility concept alongside `Visible`/`IsApplicable`. | Rejected |
| C | Hybrid: tabs, but auto-switch only highlights the tab without selecting it | Never moves anything behind the commander's back, but it doesn't solve "clicking tabs mid-activity". | Rejected |

## Design

### 1. Mode definitions (Core)

A static catalog in `EDNexus.Core` (e.g. `Modes/ModeCatalog.cs`). Each entry has:

- `ModeId` (stable string: `combat`, `trading`, `hauling`, `exploration`, `mining`, `exobio`,
  `onfoot`, `carrier`)
- a localizable display name. Strings go in a `.resx` in the App, as with the existing
  `*CardStrings.resx`. Core carries only the id.
- `DefaultCards`: ordered card ids for the curated set
- `Priority`: used when several modes trigger at once (see §3)

**Curated sets** are a proposal. The builder maps the names to the real card ids and may adjust:

| Mode | Cards (card ids) |
|---|---|
| Combat | `ship`, `bounties`, `missions`, `factions`, `session` |
| Trading | `market`, `trade`, `cargo`, `route` |
| Colonisation/Hauling | `colonisation`, `shopping`, `cargo`, `carrier`, `route` |
| Exploration | `exploration-session`, `survey`, `exobio`, `route`, `ship` |
| Mining | `mining`, `cargo`, `market`, `session` |
| Exobiology | `exobio`, `exploration-session`, `route` |
| On foot | `materials`, `engineers`, `missions`, `ramtah` |
| Carrier ops | `carrier`, `cargo`, `market`, `colonisation` |

### 2. Mode tabs (persistence)

- Add `string? ModeId` to `Workspace`. A null value means an ordinary tab, as today. It's an
  additive field, so older builds ignore it. The downgrade caveat already documented in
  `DashboardSettings` still applies.
- Add `ModeSettings` to `AppSettings`:
  - `Enabled` (master switch, default **false**)
  - `AutoSwitch` (default **true** once modes are enabled)
  - `DisabledModes` (set of `ModeId`; each mode can be turned off individually)
  - `ReturnDelaySeconds` (default **60**; not exposed in the UI in v1)
- **Turning modes on** (Settings) creates a tab for each enabled mode that doesn't have one yet
  (matched by `ModeId`), filled from `DefaultCards`. It never touches existing tabs. Turning a mode
  off stops it auto-switching and asks whether to remove its tab. Turning the master switch off
  stops all switching but **keeps each tab's `ModeId`**, so turning modes back on takes the same
  tabs back, with their cards as the commander left them, and creates no duplicates. *(Call made
  during the doc review.)*
- **Tab names follow the app language.** A mode tab's name is worked out from its `ModeId` at
  display time until the commander renames it. Add `bool CustomName` (or a nullable stored name) to
  `Workspace` for that. Mode tabs skip `WorkspaceLayout.Create`'s clash renaming, so an existing
  "Trading" tab sits next to the mode tab rather than producing "Trading 2". This follows the
  project-wide rule that text must stay translatable. *(Call made during the doc review.)*
- **Code pitfalls found in review:** `WorkspaceLayout.Resolve` rebuilds `Workspace` objects copying
  only Id/Name/Cards, so it must also copy the new fields or they're silently dropped on load. And
  `SelectWorkspace`/`SaveLayout()` save the shown tab as the startup tab, so auto-switching needs a
  path that skips that save (see §4).
- A mode tab behaves like any tab: the commander can add, remove, resize and reorder its cards, and
  rename or reorder the tab. Deleting a mode tab disables that mode (otherwise the next trigger
  would have nowhere to go). Turning the mode back on re-creates the tab.

### 3. Triggers (Core)

A `ModeDetector` service in Core subscribes to the bus and reads `CommanderState`. It owns its own
derived state and never writes `CommanderState` (convention 1). It parses defensively through
`JournalEntry` helpers (convention 2). For each mode it raises **activity pulses**, and for some
modes a **held condition** (a state that keeps the mode active while it lasts).

| Mode | Pulse events | Held while |
|---|---|---|
| Combat | `UnderAttack`, `Interdicted`/`Interdiction`, `ShipTargeted` with a hostile/wanted target, `Bounty`, `FactionKillBond` | `HardpointsDeployed` (not in SRV/on foot) |
| Trading | `MarketBuy`, `MarketSell` (excluding colonisation depot deliveries) | none |
| Colonisation/Hauling | `ColonisationContribution`, `MarketBuy` of a commodity on the active depot's shopping list, `CargoTransfer` to/from a carrier | none |
| Exploration | `FSSDiscoveryScan`, `FSSAllBodiesFound`, `SAAScanComplete`, `Scan` (detailed) | none |
| Mining | `ProspectedAsteroid`, `MiningRefined`, `AsteroidCracked`, `LaunchDrone` of type Prospector/Collection | none |
| Exobiology | `ScanOrganic` | `Flight == OnFoot`/`Srv` on a body with a bio signal *(optional, builder's call)* |
| On foot | `Disembark` (to the surface or a settlement, not into a station concourse) | `Flight == OnFoot`, excluding station concourses |
| Carrier ops | `CarrierJumpRequest`, `CarrierStats`, `CarrierTradeOrder`, `CarrierDepositFuel`; `Docked` at own `CarrierId` | `Docked` at own carrier |

Event names and field shapes must be checked against real journals and the existing trackers
(`CrimeTracker`, `MiningTracker`, `ColonisationTracker`, `ExplorationTracker`). Several already parse
these events and are the reference for field names.

**Active mode.** A mode is *active* while it's held, or for `ReturnDelaySeconds` after its last
pulse. When several modes are active at once, the highest `Priority` wins. Proposed order: Combat >
On foot > Exobiology > Mining > Carrier ops > Hauling > Trading > Exploration. Combat preempts
everything; Exploration is the lowest because its pulses are constant on a trip.

The detector knows nothing about settings. It exposes the full set of active modes, ranked
(`ActiveModes`), and an `ActiveModesChanged` event. The **switcher** picks the highest-ranked mode
that is enabled and has a tab, so a disabled Combat doesn't block Trading. The CLI timeline prints
the raw ranked set. *(Call made during the doc review.)* It also takes an
injectable clock, so the timings can be unit-tested. **Replay of history must not trigger
switches.** The detector ignores events from the startup catch-up replay and only reacts once the
watcher is tailing live. The builder should check how other live-only features (voice callouts)
make that distinction.

### 4. Switching (App)

A `ModeSwitcher` in the App sits between `ModeDetector.ActiveModeChanged` and
`MainWindowViewModel.SelectWorkspace`:

- **Mode becomes active** (and auto-switch is on, and the mode is enabled and has a tab): remember
  the current tab as the *return tab* (only if no auto-switch is already in effect), then select the
  mode's tab.
- **Mode switches to another mode** (e.g. Trading → Combat): select the new mode's tab. Keep the
  original return tab.
- **No mode active any more:** return to the return tab, then clear it.
- **The commander clicks a tab themselves** while an auto-switch is in effect: clear the return tab.
  Their choice stands, and nothing auto-returns. **The mode that was showing is snoozed**: further
  pulses of it don't switch back, until that mode goes inactive (no held condition, and its return
  delay has run out). After that, it can trigger again as normal. A *different* mode becoming the top
  active mode still switches (e.g. Trading snoozed, then Combat starts). This is the commander's
  decision: "no, stay away". The detector only needs `ActiveModesChanged`, with no separate pulse
  event; the snooze lives in the switcher.
- **Already on the mode's tab** (the commander went there by hand): no switch, and no return tab is
  recorded.
- **Don't switch mid-interaction:** while a card drag or a tab rename is in progress, defer the
  switch until it ends.
- If the return tab was deleted in the meantime, stay where you are.

Auto-switching only selects the tab. It doesn't save the active tab as `ActiveWorkspaceId`, so the
app starts on the commander's own choice and not on whatever mode was last triggered. A manual click
saves it as today.

### 5. Reset a mode's cards

A mode tab's context menu (wherever "rename tab" lives today) gets **"Reset cards to mode
defaults"**. It replaces that tab's cards with `DefaultCards` at their default widths, in automatic
column placement, uncollapsed. It's a pure function in Core, in the style of
`DashboardLayout.Defaults`, so it can be unit-tested. It asks for confirmation first, because it
throws away the commander's arrangement of that tab. The existing "Reset layout" keeps its current
meaning (it restores the shipped order of the cards on the current page).

### 6. Settings UI

A **Modes** section in Settings has:

- a master switch, "Use activity modes"
- a switch for "Switch automatically during play"
- one switch per mode (with a one-line description of what triggers it)
- a "Reset all mode tabs" button (asks for confirmation). It applies to **enabled modes only**: it
  re-creates their missing tabs and resets the cards of their existing ones. It doesn't re-enable
  modes the commander turned off. *(Call made during the doc review.)*

All text is localizable (`.resx`, named-argument formatting). No layout assumes English text length
(global CLAUDE.md). Colours and spacing come from `Theme.axaml` only (convention 8).

### 7. Developer mode

A `ModesSampleSource` (registered in `DeveloperMode.Sources`) emits short bursts of each mode's
events through the real bus. That lets a developer watch auto-switch and the return after the delay
without the game running (convention 7). A shortened `ReturnDelaySeconds` in dev mode is the
builder's call.

### 8. CLI

`--once --modes` replays the journal through `ModeDetector`, with live-only gating turned off for
the replay. It prints the mode timeline (timestamp → active mode), so the triggers can be checked
against real journals. This is how the Definition of done's "validated against real journal data"
gets met.

## Testing

- **Core unit tests:** each mode's pulses and held conditions; priority resolution; the return delay
  using a fake clock; replay events ignored; unknown or malformed events don't throw.
- **App unit tests:** the `ModeSwitcher` state machine (return tab recorded and cleared, manual click
  cancels the return and snoozes the mode until it goes inactive, a different mode overrides the snooze, deferral during a drag, return tab deleted); mode tab creation that doesn't
  touch existing tabs; reset of a mode's cards.
- **Real data:** a `--once --modes` timeline over the developer's own journals for a combat
  session, a trading run and an exploration trip.

## Constraints

Conventions 1–8 in AGENTS.md apply. Of note: the detector never writes `CommanderState`; parsing
stays defensive; everything is cross-platform; no hardcoded colours; all player-facing text is
localizable.

## Left to the builder

- Exact card ids for each curated set, and small adjustments to it.
- Exact event field checks (e.g. how to tell a station concourse from the surface on `Disembark`;
  hostile vs. friendly `ShipTargeted`).
- Whether Exobiology gets a held condition.
- Where the mode tab's context menu item sits, and whether mode tabs show a small mode icon (from
  the existing outline icon set only).
- Splitting the work into PRs. Suggested order: Core detector + CLI timeline → persistence and tab
  creation → switcher → settings UI + reset → dev sample source.

## Calls made without explicit sign-off

- The modes beyond the four the commander named, and their priority order.
- Modes default to off. Turning them on adds tabs and never reshuffles existing ones.
- No editing of trigger rules in v1.
- A manual tab click cancels the pending return.
- Auto-switch doesn't change which tab the app opens on at startup.
