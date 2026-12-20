# ADR 0001: Split Elite Dangerous and Star Citizen into two apps

- Status: accepted (defaults chosen 2026-12-20; names are easy to change, see "Renaming")
- Issue: #403, epic #402

## Context
The Star Citizen Developer Terms (#371) limit SDK-derived code to Star Citizen-only tools and ask
for own branding. EDNexus ships Star Citizen as a mode inside an Elite Dangerous app. We split it
into two apps that share game-agnostic code through libraries.

## Decisions

| Question | Decision |
|---|---|
| Star Citizen app name | **VerseNexus** (working name). No "Star Citizen", "RSI" or CIG marks in the name; "for Star Citizen" only as plain text. |
| Shared libraries | `src/Nexus.Core` (no UI, no game types) and `src/Nexus.UI` (Avalonia shell pieces, no game types). Namespaces match the project names. |
| SC app projects | `src/VerseNexus.App` (desktop), `src/VerseNexus.Cli` (headless harness), tests in `tests/VerseNexus.*.Tests`. |
| Elite app | Keeps `EDNexus.*` names, ids and settings unchanged. |
| SC game libraries | `StarCitizen.Telemetry`, `StarCitizen.GameLog`, `StarCitizen.Community` stay as they are (NuGet work in #372). Only VerseNexus projects reference them. |
| Repo layout | One repo, one solution (`EDNexus.slnx`). Shared code is a project reference, no internal NuGet feed. |
| Release cadence | One tag (`v0.0.N`) builds and releases both apps. Assets are prefixed `EDNexus-` / `VerseNexus-`; each app's updater only takes its own prefix. The SC independence disclaimer goes only on VerseNexus assets/notes. |
| Settings / data folder | VerseNexus uses its own folder (`VerseNexus` next to `EDNexus` under the same base, via `AppDataPaths`). On first run it imports SC settings from EDNexus (#408). |
| Windows identity | New Inno Setup AppId `{F1DCA3C0-146F-4A91-8AC7-23D6BE1D2E6F}`, own AUMID / single-instance key `VerseNexus`. |
| Flatpak / winget | `io.github.Signal_Thread.VerseNexus` / `SignalThread.VerseNexus`. |
| Discord Rich Presence | VerseNexus needs its own Discord application id (maintainer creates it). Until then it reuses the current SC presence id from settings. |
| Plugins (#67) | Elite only for now. Plugin abstractions expose Elite state. |
| Twitch | Elite only. |

## Dependency rule
```
EDNexus.App ──► EDNexus.Core ──► Nexus.Core
     └──────► Nexus.UI ─────────► Nexus.Core
VerseNexus.App ──► Nexus.UI, Nexus.Core, StarCitizen.*
```
`Nexus.*` must not reference `EDNexus.*` or `StarCitizen.*`; `EDNexus.*` must not reference
`StarCitizen.*` or `VerseNexus.*`. Architecture tests enforce this.

## Renaming
The product name shown to users lives in one place per app (`AppIdentity` constants and the
`Product` MSBuild property). Renaming projects/namespaces later is a mechanical find-and-replace.
