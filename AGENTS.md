# AGENTS.md

Operating guide for humans and AI agents working on **EDNexus**. Read this before making changes.

## What this is

A single cross-platform desktop app that replaces the sprawl of Elite Dangerous companion tools
(market, routes, exobiology, colonisation, materials). It is driven entirely off the game's own
data — no memory reading, no injection.

## Build / run / test

```sh
# Build everything (note: .NET 10 uses the .slnx solution format)
dotnet build EDNexus.slnx

# Run the desktop app
dotnet run --project src/EDNexus.App

# Headless engine harness — replays the latest journal and prints commander state
# (plus the active colonisation depot + shopping list, when one is in range, and the current
# ship's Coriolis/EDSY links with every ship in the fleet cache, swept from all journals on disk,
# and the Ram Tah missions, held-vs-required counts and Guardian sites, also swept from every journal).
# This is the fastest way to validate engine/feature changes against real data.
dotnet run --project src/EDNexus.Cli -- --once

# Cost an engineering roll against the live inventory (shopping list + trader hints).
# Omit the blueprint id to list every plannable blueprint.
dotnet run --project src/EDNexus.Cli -- --once --plan fsd_increased_range 5 3

# Also look the current system's factions up on EliteBGS (one request, not cached on disk) and merge them
# into the Factions section, which is otherwise journal-only. Prints "UNAVAILABLE (...)" when the API fails.
dotnet run --project src/EDNexus.Cli -- --once --elitebgs

# Ask Spansh for the nearest station offering each service the Nearest Services card knows
# (per flavour for material traders / tech brokers), measured from the current system. Network, uncached.
dotnet run --project src/EDNexus.Cli -- --once --services

# Ask Spansh's trade router for the most profitable route from the docked station, using the ship's cargo
# rack, the credit balance and the ship's pad size. Optional: hop count and longest hop in ly (default 4 30).
# Needs a journal that ends docked. Network, uncached.
dotnet run --project src/EDNexus.Cli -- --once --trade-route 4 30

# Plot a Road to Riches (riches) or exobiology (exobio) route from the current system at the ship's laden
# jump range, printing each stop's bodies and values (or Spansh's reason on failure). Optional: radius in ly
# and minimum body value in cr (default 25 100000). The Route card plots the same way. Network (one Spansh
# job), uncached. The router form fields are still unverified against the live service (#247).
dotnet run --project src/EDNexus.Cli -- --once --explore-route riches 25 100000

# Ask Spansh for the nearest bodies of a type (earthlike, water, ammonia, hmc; default earthlike) to the
# current system, as the Route card's body finder does. Network, uncached.
dotnet run --project src/EDNexus.Cli -- --once --nearest-body ammonia

# Create a region survey (sphere: centre + radius in ly, or a boxel / a system in it) by listing its systems
# on Spansh, fill it from every journal on disk, and print progress, the nearest system still to do and a short
# visiting order. --survey-scan counts a system done only once fully scanned. The app's saved surveys are always
# printed read-only. Network, uncached; the harness never writes surveys.json.
dotnet run --project src/EDNexus.Cli -- --once --survey "Sol" 25
dotnet run --project src/EDNexus.Cli -- --once --survey-boxel "Synuefe XR-H d11" --survey-scan

# Look up one Raven Colonial project by its share link or build id, as adopting it in the
# Colonisation card would (one read-only GET, uncached), with its shopping list against the live hold.
dotnet run --project src/EDNexus.Cli -- --once --raven "https://ravencolonial.com/#build=<build id>"

# Replay the latest journal through the activity-mode detector and print each change of active
# modes (journal timestamps are its clock; Status.json-held modes are not replayed). Offline.
dotnet run --project src/EDNexus.Cli -- --once --modes

# Print the exact payload the Twitch extension would show viewers, from the live journal.
# Add --show-credits to include the balance (withheld by default, as in the app).
dotnet run --project src/EDNexus.Cli -- --twitch-card

# Load plugins (EDNEXUS_PLUGINS_DIR or the default folder) before the replay and print a
# per-plugin summary. Consent is the app's own, read-only from its settings.json (never written):
# only plugins approved in Settings -> Plugins run, with the granted capabilities, and plugins disabled
# there are skipped. Approved plugin code runs in-process against your REAL journal; a stderr warning,
# written before any plugin code runs, names each plugin running with network+events/state.
# UI registrations are counted, not rendered; storage is the real sandboxed backend, but under a
# scratch data root removed on exit, so it cannot touch the app's copy's data. The harness uses the
# same PluginRuntime as the app. Like the app, loading runs install recovery on the plugins folder, so
# it is not read-only. With no per-user plugins folder nothing is loaded (no temp-folder fallback).
dotnet run --project src/EDNexus.Cli -- --once --plugins

# Opt-ins: --trust-plugins grants every declared capability and ignores the app's grants and disabled
# flags (plugin development, CI; warned about up front; only for plugins you trust). It also works with
# --plugin and --plugins-strict. --plugins-real-data gives --plugins storage in the real
# <plugins folder>/<id>/data instead of the scratch root.
dotnet run --project src/EDNexus.Cli -- --once --plugins --trust-plugins
dotnet run --project src/EDNexus.Cli -- --once --plugins --plugins-real-data

# Load just one plugin folder (it is copied to a temp folder first, bounded in size, links skipped,
# and removed on exit; sibling plugins are never scanned; its storage is that copy). Not combinable
# with --plugins. A plugin you are developing has no grant in the app, so add --trust-plugins.
dotnet run --project src/EDNexus.Cli -- --once --plugin path/to/com.example.myplugin --trust-plugins

# CI mode: as --plugins, but exit 1 on any plugin that is not Loaded (Denied included; Disabled in the
# app is not a problem), handler/log error, drain timeout or unload problem. Exit status otherwise:
# 0 ok, 1 no journal, 2 usage error / harness cannot start. CI has no app grants, so pair it with
# --trust-plugins. Plugins are gated against the CLI's AssemblyInformationalVersion; override with
# EDNEXUS_APP_VERSION.
dotnet run --project src/EDNexus.Cli -- --once --plugins-strict --trust-plugins

# EXPERIMENTAL: replay Star Citizen's Game.log and print the
# derived session; --watch follows the live file. See docs/STAR_CITIZEN.md.
dotnet run --project src/OrbitOS.Cli -- [--sc-log <Game.log>] [--events] [--watch]

# EXPERIMENTAL: community data (network, in-memory cache only; see src/StarCitizen.Community/README.md).
# Ship specs from the Star Citizen Wiki API (display or telemetry class name), and the top single-hop UEX
# trade runs for a hold size and budget (default 96 SCU, 100000 aUEC; optional UEX_API_TOKEN), then a looping
# route from --from <place> (what the Trade routes card plans).
dotnet run --project src/OrbitOS.Cli -- --sc-ship DRAK_Cutlass_Black
dotnet run --project src/OrbitOS.Cli -- --sc-trade 96 100000 --from "Area18"

# Unit tests (xUnit v3 on Microsoft.Testing.Platform; global.json opts dotnet test into it, so the
# solution/project goes after --solution/--project). Filter with xUnit's own options, e.g.
# dotnet test --project tests/EDNexus.Tests --filter-class "*ExplorationTrackerTests"
dotnet test --solution EDNexus.slnx

# Build the sample plugin and run it through the plugin host against a synthetic journal
# (the build assembles samples/HelloCommander/out/com.ednexus.samples.hellocommander/).
dotnet build samples/HelloCommander/HelloCommander.csproj
dotnet run --project src/EDNexus.Cli -- --once --dir samples/HelloCommander/sample-journal \
  --plugin samples/HelloCommander/out/com.ednexus.samples.hellocommander --trust-plugins
```

The CLI `--once` harness is the primary way to validate against real journal data; `EDNexus.Tests`
covers the pure engine logic. Both should stay green.

## Architecture

```
Journal.*.log + *.json  ──►  JournalWatcher  ──►  JournalEventBus  ──►  StateTracker  ──►  CommanderState
                                                        │                                        │
                                             feature modules subscribe                 UI / overlay / voice read
```

| Project | Role |
|---|---|
| `src/EDNexus.Core` | Engine + feature services. No UI dependencies. Elite Dangerous only: no `SignalThread.Orbit`/`StarCitizen.*`/`OrbitOS.*` reference (`tests/EDNexus.App.Tests/ArchitectureTests.cs` enforces it for Core, App and Cli). `AppSettings.LegacyStarCitizen` keeps the old Star Citizen settings section verbatim for OrbitOS to import; never read or reshape it. |
| `src/Nexus.Core` | Game-agnostic shared library (ADR 0001): settings file store and shared settings, updates, crash-report scrubbing, Discord RPC client, voice abstraction, keybind backup, radio. Must not reference `EDNexus.*`, `SignalThread.*`, `StarCitizen.*` or Avalonia (`tests/Nexus.Core.Tests` enforces it). |
| `src/Nexus.UI` | Game-agnostic Avalonia library (ADR 0001): palettes (`Themes/Palettes`) and `AppTheme`, shared dashboard styles, `MasonryPanel`, the `DashboardCard` base and workspace tabs, dialogs, consent/info/open-source windows, and shell services (updates, log retention, UI exception policy, crash reporting and usage statistics, keybind backup, voice). Apps pass in what is theirs (`AppIdentity`, licence list, keybind sources, modes). Must not reference `EDNexus.*`, `SignalThread.*`, `StarCitizen.*` or `OrbitOS.*` (`tests/Nexus.UI.Tests` enforces it). |
| `src/EDNexus.App` | Avalonia 12 desktop UI (MVVM via CommunityToolkit.Mvvm). |
| `src/EDNexus.Cli` | Headless harness for validation. |
| `src/OrbitOS.Cli` | EXPERIMENTAL. Headless Star Citizen harness (Game.log replay, telemetry probe, Wiki/UEX lookups); references only `SignalThread.Orbit` and `StarCitizen.*`. |
| `src/OrbitOS.App` | The Star Citizen desktop app (ADR 0001), executable `OrbitOS`: built on `Nexus.Core`, `Nexus.UI`, `SignalThread.Orbit` and `StarCitizen.*`, never `EDNexus.*`/`SignalThread.Elite` (`tests/OrbitOS.App.Tests` enforces it). `dotnet run --project src/OrbitOS.App -- --sample` starts it on sample data. Product docs: `docs/ORBITOS.md`; licence notices: `packaging/notices/` (only OrbitOS ships the Star Citizen Developer Terms); licence list: `src/OrbitOS.App/Assets/third-party-licenses.json` (`tools/Update-ThirdPartyLicenses.ps1 -Assets src/OrbitOS.App/obj/project.assets.json -Out src/OrbitOS.App/Assets/third-party-licenses.json`). |
| `src/EDNexus.Ebs` | Twitch Extension Backend Service (ASP.NET): relays commander state to viewers. Being replaced by `ebs-worker/`; keep both in step until the cutover is done and this project is removed. |
| `ebs-worker/` | The same EBS as a Cloudflare Worker (Hono + TypeScript + D1). Same HTTP contract. `cd ebs-worker && npm test`; see its README. Uses Wrangler (it has a Wrangler config). |
| `extension/` | The Twitch extension frontend (vanilla HTML/CSS/JS, no build step). |
| `src/EDNexus.Plugins.Abstractions`, `src/EDNexus.Plugins.Hosting` | Plugin SDK contract (plugins reference only this) and the plugin loader/installer/bridge. |
| `src/StarCitizen.Community` | EXPERIMENTAL. Standalone clients for the Star Citizen Wiki API (ship specs) and UEX Corp API 2.0 (prices, terminals) with trade/mining helpers; see its README. |
| `src/SignalThread.Elite` | Standalone Elite Dangerous library, published to NuGet: journal reader (`Journal`) and clients for EDDN, EDSM, EliteBGS, Galnet, Inara, Raven Colonial and Spansh. Public API: no reference to EDNexus. See [`docs/libraries.md`](docs/libraries.md) for packaging and releases. |
| `src/SignalThread.Orbit` | EXPERIMENTAL. Standalone Star Citizen library, published to NuGet: telemetry client (`Telemetry`) and Game.log reader (`GameLog`); see `docs/STAR_CITIZEN.md` and `docs/libraries.md`. |
| `samples/HelloCommander` | Sample plugin + template. Its build assembles `out/<id>/` (git-ignored); `tests/EDNexus.Samples.Tests` loads it through the real host. |

Plugin authoring (manifest, capabilities, lifecycle/threading, packaging, SDK versioning) is
documented in **[`docs/PLUGINS.md`](docs/PLUGINS.md)**; the on-disk format spec is
`src/EDNexus.Plugins.Hosting/PLUGIN_FORMAT.md`. Keep both in step with the code when you change the
SDK or host: `docs/PLUGINS.md` says explicitly what is not implemented, so update it when that changes.

Key types: `JournalWatcher`, `JournalEntry` and `JournalEventBus` in `src/SignalThread.Elite/Journal`;
`StateTracker`, `CommanderState` and `EngineHost` in `src/EDNexus.Core`.

## Design system

The palette, type scale, spacing/radius, component patterns and icon/logo assets shared by the
desktop app and the Twitch extension are documented in the **EDNexus design system**:
<https://claude.ai/artifact/8G7pW33gGu6SFvVockTpcd>. It is the source of truth for both surfaces —
consult it before adding a color, font size, spacing value, or icon, rather than picking a new one
ad hoc. The actual token values live in code, not just the doc:

- Desktop: `src/Nexus.UI/Themes/Palettes/Orange.axaml` (a global `ResourceDictionary` merged in
  `App.axaml`; `Blue.axaml` beside it has the same keys) — reference brushes with `{StaticResource ...}`, never a literal hex color.
- Desktop frames: put a card in `<controls:CardFrame Classes="card">` (a banner without a `DashboardCard` behind it
  drops the class), never a `Border`. Its frame is lit by `CardAlerts.Apply`: a warning lights one card, a critical alert
  every card. Headers, tabs and readouts use `{StaticResource HudFont}` (`src/Nexus.UI/Themes/Fonts.axaml`).
- Extension: `extension/css/tokens.css`, imported by both `extension/css/card.css` and
  `extension/css/config.css` — reference `var(--ednx-...)`, never a literal hex color.
- Brand assets (logo, app icon, the overlay's outline icon set) live under `assets/` in this repo
  and are mirrored into the design system doc as real files, not descriptions.

## Conventions (do not violate without discussion)

1. **One writer.** Only `StateTracker` mutates `CommanderState`. Feature modules and the UI *read*
   it. New event handling goes through `StateTracker` or a dedicated feature service that owns its
   own derived state.
2. **Parse defensively.** Journal events change between game updates. Read fields off the raw
   `JsonElement` via `JournalEntry` helpers; never assume a field exists. Unknown events must not
   throw — the bus isolates handler errors, but don't rely on that.
3. **Prefer `_Localised` names** for anything shown to the user (`GetLocalised(...)`).
4. **Cross-platform first.** Target behaviour that works on Windows, Linux, and macOS. Anything
   OS-specific (overlay, native TTS) goes behind an interface with a no-op fallback.
5. **Never commit** real journal files, tokens, or `bin/`/`obj/`.
6. **Match surrounding style** — nullable enabled, file-scoped namespaces, XML docs on public types.
7. **Developer mode.** Every card is exercisable without the game running via `EDNexus.Core.Dev`:
   each feature inherits a `JournalSampleSource` that emits random-but-valid journal events through
   the real bus (so it also exercises the parsers). When you add a card, add a matching sample
   source and register it in `DeveloperMode.Sources`. It's enabled from **Settings → Developer
   Options** (off every launch, not persisted) and the whole subsystem is gated by
   `FeatureFlags.DeveloperTools` — set the `DISABLE_DEVTOOLS` build symbol or `EDNEXUS_DEVTOOLS=false`
   to strip it. Keep dev tooling behind that flag.
8. **No hardcoded colors.** Every color in `src/EDNexus.App` and `src/Nexus.UI` comes from the palette (`src/Nexus.UI/Themes/Palettes`) via
   `{StaticResource ...}`; every color in `extension/` comes from `extension/css/tokens.css` via
   `var(--ednx-...)`. See **Design system** above before introducing a new one.
9. **No silent failures.** A `catch` that carries on calls `Failures.Report("Area: step", ex)` (`Nexus.Core.Telemetry`), which
   logs it and sends it to Sentry only when it is a *fault* and the user has opted in. `FailureClassifier` decides which:
   - *environmental* (no network, a service down, a locked file): the local log. Retry or do without.
   - *the user can fix it* (a refused key or sign-in, a full disk): call `Failures.Prompt` with what to do, and
     `UserPrompts.Clear` once it works again. Never sent to Sentry.
   - *fault* (a bug, data in a shape we don't understand): log, send, and recover as well as possible.

   Keep the area text constant (it groups reports) and free of user data. OrbitOS sends it, but not the exception's message
   (Star Citizen Developer Terms), so nothing from the telemetry may go in it. The same goes for its usage statistics (`UsageMetrics`): count what the player does in
   OrbitOS, never what the game reports. Not failures, so not reported: cancellation the
   app asked for, and input a person is still typing. Start background work with `.Forget(...)`, never `_ =`. The
   `SignalThread.*` and `StarCitizen.Community` libraries can't reference `Nexus.Core`: they call `LibraryFaults` (`src/Shared`), which
   `LibraryFaultListener` picks up. In `ebs-worker/` the same three kinds go through `report()` in `src/report.ts`; in
   `extension/` use `logFailure` (console only).

## How work is organised

- The roadmap lives in the **Epic** (issue #7) and per-phase issues, each tied to a milestone.
- Each phase ships on a branch → PR → `main`. Reference the issue with `Closes #N`.
- Tasks labelled **`agent-ready`** are scoped tightly enough to hand to an agent; use the
  **🤖 Agent task** issue form to create more.

## Definition of done

- Builds clean with no new warnings.
- Validated against real journal data (via the app or `--once` harness).
- Honours the conventions above.
- PR description says what was verified and how.
