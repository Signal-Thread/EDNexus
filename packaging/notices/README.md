# Per-app licence notices

EDNexus and VerseNexus ship separately ([ADR 0001](../../docs/adr/0001-split-elite-and-star-citizen-apps.md)),
so each app has its own third-party notices file, installed next to the app as `THIRD-PARTY-NOTICES.txt`.

| App | Notices file in the repo | Also installed |
|---|---|---|
| EDNexus | [`THIRD-PARTY-NOTICES.txt`](../../THIRD-PARTY-NOTICES.txt) (repo root, linked by `src/EDNexus.App/EDNexus.App.csproj`) | |
| VerseNexus | [`VerseNexus-THIRD-PARTY-NOTICES.txt`](VerseNexus-THIRD-PARTY-NOTICES.txt) | `LICENSES/LicenseRef-StarCitizen-Developer-Terms.txt` |

Only VerseNexus ships the Star Citizen Developer Terms. The Developer Terms text has one copy in the repo,
`src/StarCitizen.Telemetry/Protos/LicenseRef-StarCitizen-Developer-Terms.txt`, next to the vendored `.proto`
files it covers; it is not duplicated here, so a new SDK release updates one file.

## Wiring (for `src/VerseNexus.App/VerseNexus.App.csproj`, #407)

```xml
<ItemGroup>
  <None Include="..\..\packaging\notices\VerseNexus-THIRD-PARTY-NOTICES.txt" Link="THIRD-PARTY-NOTICES.txt"
        CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
  <None Include="..\StarCitizen.Telemetry\Protos\LicenseRef-StarCitizen-Developer-Terms.txt"
        Link="LICENSES\LicenseRef-StarCitizen-Developer-Terms.txt"
        CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
</ItemGroup>
```

## Until Star Citizen mode leaves EDNexus

EDNexus still contains Star Citizen mode, so its `THIRD-PARTY-NOTICES.txt` keeps the Star Citizen
telemetry schema notice for now. When SC mode is removed from EDNexus (#407), remove that section from the
EDNexus file.

Known gap: EDNexus ships gRPC for .NET and Google.Protobuf today (through `StarCitizen.Telemetry`) but its
notices file does not list them. Either add them to the EDNexus file or, better, remove SC mode from EDNexus
so it no longer ships them.

## Keeping them in step

When a shipped dependency is added or changes licence, update the notices file of every app that ships it.
Both apps share the desktop stack (Avalonia, SkiaSharp, Inter, Sentry, DiscordRichPresence, LibVLCSharp via
`Nexus.Core`), so most changes touch both files. Only VerseNexus lists gRPC for .NET and Google.Protobuf
(used by `StarCitizen.Telemetry`). If `VerseNexus.App` ends up not shipping a component listed here
(for example LibVLC, if it has no radio), remove it from its file.
