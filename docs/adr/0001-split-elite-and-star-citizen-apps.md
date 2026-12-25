# ADR 0001: Split Elite Dangerous and Star Citizen into two apps

- Status: accepted (defaults chosen 2026-12-20; names are easy to change, see "Renaming")
- Superseded in part by [ADR 0002](0002-orbitos-in-its-own-repository.md): the repo layout, the release cadence and the shared pages
- Issue: #403, epic #402

## Context
The Star Citizen Developer Terms (#371) limit SDK-derived code to Star Citizen-only tools and ask
for own branding. EDNexus ships Star Citizen as a mode inside an Elite Dangerous app. We split it
into two apps that share game-agnostic code through libraries.

## Decisions

| Question | Decision |
|---|---|
| Star Citizen app name | **OrbitOS**, decided by the user on 2026-12-20, replacing the working name VerseNexus (under which the `v1.0.0-rc` pre-release shipped). No "Star Citizen", "RSI" or CIG marks in the name; "for Star Citizen" only as plain text. |
| Shared libraries | `src/Nexus.Core` (no UI, no game types) and `src/Nexus.UI` (Avalonia shell pieces, no game types). Namespaces match the project names. |
| SC app projects | `src/OrbitOS.App` (desktop), `src/OrbitOS.Cli` (headless harness), tests in `tests/OrbitOS.*.Tests`. |
| Elite app | Keeps `EDNexus.*` names, ids and settings unchanged. |
| SC game libraries | `StarCitizen.Telemetry`, `StarCitizen.GameLog`, `StarCitizen.Community` stay as they are (NuGet work in #372). Only OrbitOS projects reference them. *Update 2026-12-22: the first two are now one library, `SignalThread.Orbit`; `EliteDangerous.*` and the journal reader are now `SignalThread.Elite`. The same reference rules apply.* |
| Repo layout | One repo, one solution (`EDNexus.slnx`), confirmed by the user on 2026-12-20. Shared code is a project reference, no internal NuGet feed. |
| Release cadence | One tag (`v0.0.N`) builds and releases both apps. Assets are prefixed `EDNexus-` / `OrbitOS-`; each app's updater only takes its own prefix. The SC independence disclaimer goes only on OrbitOS assets/notes. |
| Settings / data folder | OrbitOS uses its own folder (`OrbitOS` next to `EDNexus` under the same base, via `AppDataPaths`). On first run it copies a pre-release's `VerseNexus` folder if OrbitOS has no settings yet, otherwise imports SC settings from EDNexus (#408). |
| Windows identity | New Inno Setup AppId `{F1DCA3C0-146F-4A91-8AC7-23D6BE1D2E6F}` (kept through the rename, so OrbitOS upgrades an installed pre-release in place), own AUMID / single-instance key `OrbitOS`. |
| Flatpak / winget | `io.github.Signal_Thread.OrbitOS` / `SignalThread.OrbitOS`. |
| Discord Rich Presence | OrbitOS has its own Discord application (id `1585894937080365220`). Art: `assets/discord/orbitos`. |
| Plugins (#67) | Elite only for now. Plugin abstractions expose Elite state. |
| Twitch | Elite only. |

## Dependency rule
```
EDNexus.App ──► EDNexus.Core ──► Nexus.Core
     └──────► Nexus.UI ─────────► Nexus.Core
OrbitOS.App ──► Nexus.UI, Nexus.Core, StarCitizen.*
```
`Nexus.*` must not reference `EDNexus.*` or `StarCitizen.*`; `EDNexus.*` must not reference
`StarCitizen.*` or `OrbitOS.*`. Architecture tests enforce this.

## Renaming
The product name shown to users lives in one place per app (`AppIdentity` constants and the
`Product` MSBuild property). Renaming projects/namespaces later is a mechanical find-and-replace.

History: the app was first built as VerseNexus (working name) and renamed to OrbitOS on 2026-12-20. Kept
under the old name for compatibility: the `VerseNexus` data folder OrbitOS copies from on first run, the
Inno AppId, and EDNexus's `VerseNexusNoticeDismissed` settings key.
