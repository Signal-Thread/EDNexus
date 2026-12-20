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

## Wiring (in `src/VerseNexus.App/VerseNexus.App.csproj`)

```xml
<ItemGroup>
  <None Include="..\..\packaging\notices\VerseNexus-THIRD-PARTY-NOTICES.txt" Link="THIRD-PARTY-NOTICES.txt"
        CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
  <None Include="..\StarCitizen.Telemetry\Protos\LicenseRef-StarCitizen-Developer-Terms.txt"
        Link="LICENSES\LicenseRef-StarCitizen-Developer-Terms.txt"
        CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
</ItemGroup>
```

EDNexus has no Star Citizen code, so its notices file has no Star Citizen section and does not list gRPC for
.NET or Google.Protobuf; `tests/EDNexus.App.Tests/ArchitectureTests.cs` fails if any of those libraries is
copied next to EDNexus again.

## Keeping them in step

When a shipped dependency is added or changes licence, update the notices file of every app that ships it.
Both apps share the desktop stack (Avalonia, SkiaSharp, Inter, Sentry, DiscordRichPresence, LibVLCSharp via
`Nexus.Core`), so most changes touch both files. Only VerseNexus lists gRPC for .NET and Google.Protobuf
(used by `StarCitizen.Telemetry`). If `VerseNexus.App` ends up not shipping a component listed here
(for example LibVLC, if it has no radio), remove it from its file.
