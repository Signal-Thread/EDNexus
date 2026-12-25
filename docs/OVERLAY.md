# In-game overlay

The overlay is a set of transparent, click-through, always-on-top windows drawn over Elite Dangerous
(borderless or windowed mode). It reads only the game's own files (journal and `Status.json`); nothing is
injected into the game.

It has two parts:

- **Text panel** (`OverlayWindow`): system, next jump, fuel, carrier countdown, bio signals,
  colonisation shortfall. Content comes from `OverlayContentBuilder`.
- **Widgets** (`OverlayWidgetWindow`, one per widget): small custom-drawn panels such as the heading
  compass. Content comes from `OverlayWidgetBuilder`.

## Platform support

| Platform | Text panel | Widgets | Notes |
|---|---|---|---|
| Windows | Yes | Yes | `WindowsOverlay`. Win32 extended styles make each window click-through and never-activating. |
| Linux | No | No | `NullOverlay`: every call is a no-op. The settings still save and load. |
| macOS | No | No | `NullOverlay`, as on Linux. |

`OverlayFactory` picks the implementation. Nothing outside `EDNexus.App/Services/Overlay` and
`EDNexus.App/Views/Overlay` touches a platform API.

## When the text panel is on screen

The text panel is temporary by default. It fades in for 8 seconds when something worth a glance changes, then
fades out. Each app names what counts as cues (`OverlayContent.Cues`, `OverlayPanel.Cues`), and
`OverlayPresence` (Nexus.Core, unit-tested) shows the panel when a cue appears that was not there before:

- **EDNexus**: a new system or next jump, low fuel, a carrier booking or cooldown, bio signals or a sample
  step, a colonisation shortfall appearing.
- **OrbitOS**: a new vehicle, a gauge turning amber or red, a warning light, countermeasures running out, a new
  place, destination or zone. An alert line also holds the panel up for as long as the line shows.

Never make a cue out of a running figure (speed, a countdown, fuel burn): the panel would never go away. A cue
that drops out and returns within 30 seconds is ignored, so a gauge at its threshold does not flicker the panel.
Only the drawn panel fades. The native window stays put, because showing and hiding a topmost window over the
game is a desktop event other apps react to.

Settings (both apps): keep it on screen all the time, seconds to show (3 to 60), how solid the background is
(0 to 100%, default 45, was 78; widgets follow it too), **Move overlay** and reset. They are saved under `Overlay` as
`AlwaysVisible`, `ShowSeconds`, `BackgroundOpacity`, `X` and `Y`. Widgets are not timed: they already appear only
when they have something to show.

## How widgets work

```
CommanderState ──► OverlayWidgetBuilder.Build ──► OverlayWidgetFrame ──► IOverlay.UpdateWidgets
   (each 250 ms UI tick)                          (id → snapshot)        (Windows: one window per widget)
```

- **Snapshots, not state.** A widget draws only from its `OverlayWidgetState` record. The window skips
  a snapshot that is `SameAs` the last one, so an idle widget costs one comparison per tick and no redraw.
  Builders round values to what the widget can show (whole degrees, metres) so small jitter does not
  count as a change.
- **One fixed-size window per widget.** A widget never resizes its window on a tick (resizing a topmost
  window over the game is a desktop event other apps react to; see #204). The size changes only when the
  commander changes the widget's scale.
- **Shown only with something to show.** A widget missing from the frame is hidden. The compass, for
  example, is hidden unless `Status.json` reports a heading (near or on a planet's surface).
- **Same visibility rule as the text panel.** With "Only show while Elite Dangerous is in front" on,
  widgets hide when another app is in front.
- **Colours** come from `Themes/Theme.axaml` only.
- **Layout maths lives in Core.** `CompassStrip` works out tick and marker positions and is unit-tested.
  `CompassWidgetView` only draws what it returns.

## Settings

Settings → Overlay & Voice → Widgets lists every widget in `OverlayWidgetCatalog` with an on/off box and
a size slider (0.5× to 3×). The choices are saved under `Overlay.Widgets.<id>` in `settings.json`:

```json
"Overlay": {
  "Widgets": {
    "compass": { "Enabled": true, "X": 1180, "Y": 12, "Scale": 1.25 }
  }
}
```

`X`/`Y` are screen pixels of the top-left corner, or null for the widget's default anchor (top centre of
the primary screen for the compass). A saved position that is no longer on any connected screen (an
unplugged monitor) falls back to the default anchor.

**Move overlay** shows the text panel and every enabled widget (with sample content, `OverlayWidgetSamples`) and
makes them draggable. Each drop is saved right away. Closing Settings ends arrange mode. **Reset positions** forgets
every saved position, the text panel's included.

![The compass in arrange mode, at 1.5×](assets/overlay/compass-arrange-sample.png)

## Adding a widget

1. Add a descriptor to `OverlayWidgetCatalog` (id, name, description, unscaled size, default anchor).
   Never rename a shipped id: it is the settings key.
2. Add an `OverlayWidgetState` record with a value-based `SameAs`.
3. Produce it in `OverlayWidgetBuilder.Build`, or leave it out when there is nothing to show.
4. Add sample content to `OverlayWidgetSamples` for arrange mode.
5. Add an `IOverlayWidgetView` control and register it in `OverlayWidgetViews.Create`.
6. Put any layout maths in Core and unit-test it.

## Exobiology sampling radar

While a species is part-sampled (#185), `SampleSiteTracker` records where the commander stood for each
`ScanOrganic` Log and Sample (live events only, and only when the live position is on that body), and
`SamplingGuide` measures the distance from the current position to each of them against the genus's
minimum distance from the bundled exobiology data. The radar draws each earlier sample with its exclusion
ring, heading up, in the warning colour while the commander is inside it and the good colour once clear.
The same samples appear on the compass as `S1`/`S2` markers, and the Exploration card shows the guide line.

Positions are saved to `exobio-samples.json` beside `settings.json`, so a restart on the same body keeps
them. They are discarded when the species' Analyse is logged, on death, when a new Log of the same species
restarts the run, and after 14 days.

| Too close | Clear |
|---|---|
| ![Radar, too close](assets/overlay/sampling-radar-too-close.png) | ![Radar, clear](assets/overlay/sampling-radar-clear.png) |

Developer Options → **Simulate exobiology sampling** lands on a body and walks a run on foot, so the radar,
markers and card line can be checked without the game.

## Compass markers

`CompassMarker` (bearing, label, distance, kind) is how position-aware features put something on the
compass: earlier exobiology samples (#185), the tracked ground target (#186), points of interest. A marker
outside the field of view is pinned to the nearer edge as a chevron, so the commander still knows which
way to turn. A marker about dead ahead is drawn above the ticks with its label beside the heading readout,
which would otherwise cover both. Pass markers to `OverlayWidgetBuilder.Build(state, markers)`, with bearings recomputed
from the current position each tick.

## Ground targets

The Ground Targets card holds named coordinates per body: **Mark here** saves the current position, **Add…**
takes typed or pasted ones (`-12.5042, 48.2210`, `12.5 S 48.2 E`, `12.5° S, 48.2° E`; ambiguous text such as
`12,5` is refused). One target is tracked at a time. While the commander is on its body, in a ship, an SRV or
on foot, the card shows distance, bearing and which way to turn, and the compass carries its marker.

`GroundTargetTracker` raises the arrival cue once, on the first live position within the arrival radius
(100 m by default, 10 m to 10 km). It can be given again after the commander has gone beyond 1.5 times the
radius, been on another body, or picked the target again. A target made with **Mark here** gives no cue until
the commander has left and come back. Distance is measured along the surface, so altitude does not count, and
the game updates its position about once a second, so a fast pass over a small radius can miss it. The cue is
a voice callout (Settings → Overlay & Voice → "Ground target reached", where the radius is also set); the card
shows "Reached" on every platform.

Targets are saved to `ground-targets.json` beside `settings.json`, with the tracked one and whether its cue
has been given. Nothing is sent anywhere.

In developer mode the card's 🎲 puts the commander at a random distance from a sample site, sometimes inside
the radius.
