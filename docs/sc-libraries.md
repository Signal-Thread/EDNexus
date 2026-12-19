# Star Citizen .NET libraries

EDNexus's Star Citizen support is built on two libraries with no EDNexus dependency, packed for NuGet so
other .NET developers can use them (#372):

| Package (working name) | Project | What it does | Licence |
|---|---|---|---|
| `SignalThread.Verse.Telemetry` | `src/StarCitizen.Telemetry` | Client for the game's local telemetry service (`sc.game.telemetry.v1` gRPC): passphrase auth, profile passphrase discovery, reconnect, merged snapshot. Read-only. | `MIT AND LicenseRef-StarCitizen-Developer-Terms` |
| `SignalThread.Verse.GameLog` | `src/StarCitizen.GameLog` | Tails and parses the client's `Game.log` into typed events and a session state. | MIT |

Both are unofficial and work with Star Citizen. **This project is unofficial and independent. It is
neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.** Package names use
our own brand, never "Star Citizen" or "RSI" (Developer Terms s.3). The final names are the maintainer's
call; each project sets its id in one property, `ScPackageId`.

Quick starts are in each package's README: [Telemetry](../src/StarCitizen.Telemetry/README.md),
[GameLog](../src/StarCitizen.GameLog/README.md).

## What's in the Telemetry package, licence-wise

- **Our code** (everything outside the namespace `Sc.Game.Telemetry.V1`): MIT.
- **RSI material**: the official schemas `api.proto` and `types.proto` (unmodified, from the Star Citizen
  SDK, see `src/StarCitizen.Telemetry/Protos/README.md`) and the C# that Grpc.Tools generates from them,
  compiled into the same assembly as `Sc.Game.Telemetry.V1`. Licensed by Roberts Space Industries under
  the Star Citizen Developer Terms and Licence.

nuget.org can't show a `LicenseRef-` expression, so the package's licence is the file `LICENSE.txt`,
built from `src/StarCitizen.Telemetry/PACKAGE-LICENSE.txt`: our MIT text, then the full Developer Terms.
The package also carries the unmodified `.proto` files and the terms text under `licenses/`. `dotnet pack`
fails if `PACKAGE-LICENSE.txt` stops containing the current terms file verbatim, so a schema/terms update
can't ship a stale licence.

The GameLog package contains no RSI material (it only recognises text patterns in a log file the game
writes on the player's PC), so it is plain MIT.

## Your obligations if you build on these packages

Anyone who uses the Telemetry package receives the schema part directly from RSI under the Developer
Terms, and the terms also apply to anyone who builds, distributes or operates a tool that connects to the
game. This is a plain-language summary for orientation, not legal advice; the full text in the package's
`LICENSE.txt` is what applies.

- **Free only.** Keep the tool, its documentation and every feature free: no fees, advertising,
  sponsorship, paywalls, paid bundles or tied purchases. Voluntary donations are allowed with conditions
  (name the recipient, say RSI neither collects nor endorses them, give donors no benefits). Commercial
  use needs RSI's written agreement. (s.2)
- **Star Citizen only.** Use the materials and adaptations only for Star Citizen, not Squadron 42 or
  another title, and not in a general-purpose product, without RSI's written permission. (s.1)
- **Your own brand.** Use your own name, describe compatibility in plain text, and state on public
  releases that your project is independent and not endorsed or supported by RSI or Cloud Imperium Games.
  No game artwork or logos (and keep StarDeck icons out of repositories and builds). (s.3)
- **Player-initiated actions only.** Send only documented commands that the player deliberately
  initiates (a button press or an accessible input). A display may update automatically from telemetry,
  but a telemetry update, timer or loop must never trigger a game action. No automation, bots or macros.
  This package doesn't call `TriggerGameAction` at all; if you add it, wire it to user input only. (s.4)
- **Keep telemetry on the device.** Process only what the player needs for the feature they chose. Keep
  telemetry on the player's PC and connected local peripherals unless the SDK documentation permits a
  specific transfer and the player turns it on. Don't sell, pool across players, track, profile or
  re-identify, or use it for advertising. (s.5)
- **Tell players first.** Before installation, explain what the tool does, its limits and how it uses
  data, and give a support and privacy contact. Keep the passphrase out of logs, crash reports and public
  code. (s.4, s.5)
- **Ship the licence.** Include the Developer Terms and required notices with every copy you distribute
  (the package's `LICENSE.txt` does this for the package itself; include it in your app's third-party
  notices). Mark any changes you make to RSI materials. (s.1)

Only the schemas and generated code carry these terms. Our own code in either package is MIT, but the
Telemetry assembly can't be used without the generated part, so in practice the rules above apply to
every application that uses the Telemetry package.

## Releasing

`.github/workflows/sc-libraries.yml` runs on a tag `sc-lib-v<version>` (for example
`sc-lib-v0.1.0-preview.1`) or by hand. It builds, runs the two SC test projects, packs both packages with
the version from the tag, and uploads the `.nupkg`/`.snupkg` files as a workflow artifact. It pushes to
nuget.org only when the `NUGET_API_KEY` Actions secret exists; without it the job stops after the
artifact. Before the first publish the maintainer needs to decide the package ids, reserve them (and,
ideally, an id prefix) on nuget.org, and add the secret.

## Follow-ups

- `SignalThread.Verse.Telemetry.Testing`: the in-process fake game server and frame fixtures (#385) as a
  third package, so other developers can test without the game.
- Public API tracking (`Microsoft.CodeAnalysis.PublicApiAnalyzers`, `PublicAPI.Shipped.txt`) once the
  snapshot/state model rework settles, and marking internals `internal`.
- `net8.0` target if it turns out to be cheap.
- Move to a separate repository once the API is stable.
