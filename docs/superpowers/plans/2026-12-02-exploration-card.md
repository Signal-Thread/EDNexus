# Exploration card Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One EXPLORATION card that shows every body in the current system with estimated map and bio value, sourced from the journal and Spansh, replacing the Exobiology card.

**Architecture:** New `EDNexus.Core/Exploration` feature service (`SystemSurveyTracker`) owns per-system body state from journal events and merges an optional remote `ISystemBodySource` (Spansh dump). A pure `CartographyValue` estimator prices bodies. The existing `ExobiologyCardViewModel` becomes `ExplorationCardViewModel` with a system section added on top.

**Tech Stack:** .NET 10, xUnit, Avalonia 12 / CommunityToolkit.Mvvm.

**Spec:** `docs/superpowers/specs/2026-12-02-exploration-card-design.md`

## Global Constraints

- One writer: only `SystemSurveyTracker` mutates survey state; it never touches `CommanderState`.
- Parse defensively off `JournalEntry` helpers / raw `JsonElement`; unknown fields never throw.
- No hardcoded colours in the App; theme brushes only.
- `TreatWarningsAsErrors` — build must stay at 0 warnings; XML docs on public types.
- No data or code copied from GPL/AGPL projects (EDMC-BioScan, StratumFinder).
- Card id stays `exobio`; title `EXPLORATION`.
- No online lookup during replay, developer mode, the CLI, or when `Exploration.LookupSystemBodies` is false.

## Review Focus

1. Jumping to a new system clears the previous system's bodies — test in Task 3.
2. Spansh data for a body the journal has already scanned must not overwrite journal facts; a later journal Scan must replace a Spansh row — tests in Task 3.
3. A Spansh reply for a system the commander has since left is dropped — test in Task 3.
4. Belts/rings/barycentres (Scan without PlanetClass/StarType, `Belt Cluster` names) are not listed as bodies — test in Task 3.
5. Malformed / unknown-shape Spansh JSON returns a failure result, never throws — test in Task 2.

---

### Task 1: Cartography value estimator

**Files:** Create `src/EDNexus.Core/Exploration/CartographyValue.cs`; Test `tests/EDNexus.Tests/Exploration/CartographyValueTests.cs`

**Interfaces — Produces:**
- `public static class CartographyValue`
  - `long PlanetScan(string planetClass, bool terraformable, double massEm, bool firstDiscovery)`
  - `long PlanetMapped(string planetClass, bool terraformable, double massEm, bool firstDiscovery, bool firstMapped, bool efficient)`
  - `long Star(string starType, double solarMasses, bool firstDiscovery)`
  - `bool IsTerraformable(string? terraformState)` — true for "Terraformable", "Terraforming", "Candidate for terraforming" (Spansh); false for "", "Not terraformable", "Terraformed".
- planetClass accepts both journal (`High metal content body`, `Earthlike body`, `Sudarsky class I gas giant`) and Spansh/EDSM (`High metal content world`, `Earth-like world`, `Class I gas giant`, `Metal-rich body`) spellings.

- [ ] Step 1: failing tests: k-values per class at mass 1 (e.g. Rocky body, not TF, mass 1, not first → round(300+300·q) = 470 → floored to 500); HMC terraformable mass 1 first-discovered scan = round((110,331·(1+q))·2.6); ELW is always TF-weighted; mapped multipliers 3.699622554 / 8.0956 / 3.3333333 and ×1.25 efficiency; Odyssey `+max(v·0.3, 555)`; star k for G, D*, N, H; `IsTerraformable` cases.
- [ ] Step 2: run, expect compile failure.
- [ ] Step 3: implement per the spec's formula section.
- [ ] Step 4: `dotnet test tests/EDNexus.Tests --filter CartographyValueTests` → PASS.
- [ ] Step 5: commit.

### Task 2: Spansh system dump client

**Files:** Modify `src/EliteDangerous.Spansh/SpanshClient.Extras.cs`, `SpanshExtraModels.cs`; Test `tests/EDNexus.Tests/Trade/SpanshSystemDumpTests.cs`

**Interfaces — Produces:**
- `Task<SpanshSystemDumpResult> GetSystemDumpAsync(long systemAddress, CancellationToken ct = default)` → GET `{BaseUrl}/dump/{id64}`.
- `SpanshSystemDumpResult { bool IsOk; SpanshSystemDump? Value; string? Error; Ok/Failure }`; Ok with null value on 404 (unknown system).
- `SpanshSystemDump(long SystemAddress, string Name, int? BodyCount, IReadOnlyList<SpanshDumpBody> Bodies)`
- `SpanshDumpBody(int? BodyId, string Name, string Type, string? SubType, double? DistanceToArrivalLs, double? EarthMasses, double? SolarMasses, double? GravityG, double? SurfaceTemperatureK, string? AtmosphereType, string? VolcanismType, string? TerraformingState, bool IsLandable, int BiologicalSignals, IReadOnlyList<string> Genuses)`

- [ ] Step 1: failing tests with a fake handler: parses a two-body fixture (star + HMC with `signals.signals["$SAA_SignalType_Biological;"]=2` and genuses); 404 → Ok(null); 500 → Failure; non-object / missing `system` → Failure; requests `/dump/{id}`.
- [ ] Steps 2–5: run (fail), implement with `SendWithRetryAsync`, run (pass), commit.

### Task 3: SystemSurveyTracker

**Files:** Create `src/EDNexus.Core/Exploration/ExplorationModels.cs`, `SystemSurveyTracker.cs`, `ISystemBodySource.cs`, `SpanshSystemBodySource.cs`; Modify `src/EDNexus.Core/Exobio/ExobiologyModels.cs` (+`WasFootfalled`), `ExobiologyCatalog.cs` (bonus rule), `ExobiologyTracker.cs` (read `WasFootfalled`); Test `tests/EDNexus.Tests/Exploration/SystemSurveyTrackerTests.cs`, add footfall tests to `ExobiologyCatalogTests.cs`.

**Interfaces — Produces:**
- `BodyEnvironment(..., string? Volcanism = null, bool? WasFootfalled = null)`; `bool FirstFootfallLikely => WasFootfalled is bool f ? !f : !WasDiscovered`. `Predict` uses it for `IsFirstDiscovery`.
- `enum BodySource { Journal, Spansh }`, `enum LookupStatus { Off, Pending, Found, NotFound, Failed }`
- `SurveyBody` record (spec's data model) with `long ScanValue`, `long MapValue`, `(long Min, long Max)? BioRange`, `bool FirstFootfall`, `bool Terraformable`, `bool IsStar`, `bool MappedByMe`, `bool ScannedByMe`.
- `SystemSurvey(long SystemAddress, string SystemName, int? BodyCount, IReadOnlyList<SurveyBody> Bodies, LookupStatus Lookup)` with `int Found`, `long UnclaimedMapValue`, `(long Min, long Max) UnclaimedBio`.
- `interface ISystemBodySource { string SourceName; Task<RemoteSystem?> GetAsync(long systemAddress, CancellationToken ct); }`, `RemoteSystem(int? BodyCount, IReadOnlyList<RemoteBody> Bodies)`.
- `SystemSurveyTracker(JournalEventBus bus, ISystemBodySource? source = null, Func<bool>? lookupEnabled = null, ExobiologyCatalog? catalog = null)`; `SystemSurvey? Current`; `event Action? Changed`; `void RequestLookup()`; `Task WhenLookupSettledAsync()`.

- [ ] Step 1: failing tests: FSDJump sets system, clears bodies; FSSDiscoveryScan sets BodyCount; planet Scan → journal body with TF flag, ScanValue/MapValue; star Scan; belt cluster ignored; FSSBodySignals count + SAASignalsFound genera → BioRange; SAAScanComplete → MappedByMe (+ efficient when ProbesUsed ≤ EfficiencyTarget); Unclaimed totals; footfall tag; live jump triggers lookup, historical does not; lookup disabled → Off; remote merge (Spansh-only body gets bio range base-min..5×-max, source Spansh); journal beats Spansh both orders; stale reply dropped; source throws → Failed.
- [ ] Steps 2–5: run (fail), implement, run (pass), commit.

### Task 4: Engine + settings wiring

**Files:** Modify `src/EDNexus.Core/EngineHost.cs`, `src/EDNexus.Core/Settings/AppSettings.cs` (+`ExplorationSettings Exploration` with `bool LookupSystemBodies = true`), `src/EDNexus.App/Views/SettingsWindow.axaml(.cs)` toggle; cache `cache/system-bodies` 1 day.

- [ ] Wire `Exploration = new SystemSurveyTracker(Bus, source, () => settings is not null && settings.Exploration.LookupSystemBodies && reportingSuppressed?.Invoke() != true)`; `Exploration.RequestLookup()` in `StartWatching`. Build + full test run green; commit.

### Task 5: Exploration card

**Files:** Rename `src/EDNexus.App/ViewModels/Cards/ExobiologyCardViewModel.cs` → `ExplorationCardViewModel.cs`; Modify `MainWindowViewModel.cs`, `Views/MainWindow.axaml` template; Modify `src/EDNexus.Core/Dev/SampleSources.cs` (exobio source also emits FSDJump, FSSDiscoveryScan, star + TF planet scans); Modify `src/EDNexus.Cli/Program.cs` (`PrintExploration`).

- [ ] Card: system header line, totals, `ObservableCollection<SurveyBodyLine>` (top 8 by TF then value), then existing sections. Developer-mode test (`DeveloperModeTests`) still green. Full build 0 warnings, full suite green; commit.

### Task 6: Docs + PR

- [ ] `Exobio/Data/SOURCES.md`: cartography formula provenance, Spansh dump terms note, footfall heuristic. README card list if it names the Exobiology card. Open draft PR.
