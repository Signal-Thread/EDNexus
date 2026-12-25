# .NET libraries

The game-specific parts of EDNexus and OrbitOS that other .NET developers can use are two libraries with no
app dependency, packed for NuGet (#372). Each is one package and one assembly, with a namespace per part:

| Package | Project | What's in it | Licence |
|---|---|---|---|
| `SignalThread.Elite` | `src/SignalThread.Elite` | Elite Dangerous: `Journal` (journal and status file reader, event bus) and clients for the community services: `Eddn`, `Edsm`, `EliteBgs`, `Galnet`, `Inara`, `RavenColonial`, `Spansh`. No package dependencies. | MIT |
| `SignalThread.Orbit` | `src/SignalThread.Orbit` | Star Citizen: `Telemetry` (client for the game's local `sc.game.telemetry.v1` gRPC service) and `GameLog` (`Game.log` reader and session state). | `MIT AND LicenseRef-StarCitizen-Developer-Terms` |

Both are unofficial. **SignalThread.Orbit is unofficial and independent. It is neither endorsed nor supported
by Roberts Space Industries or Cloud Imperium Games.** SignalThread.Elite is not affiliated with or endorsed by
Frontier Developments. Package names use our own brand, never "Star Citizen" or "RSI" (Developer Terms s.3).

`src/StarCitizen.Community` (Wiki and UEX clients) is not published: the Star Citizen Wiki API's terms don't
allow commercial use, which doesn't fit an openly licensed package.

Quick starts are in each package's README: [Elite](../src/SignalThread.Elite/README.md),
[Orbit](../src/SignalThread.Orbit/README.md).

## What's in SignalThread.Orbit, licence-wise

- **Our code** (everything outside the namespace `Sc.Game.Telemetry.V1`): MIT.
- **RSI material**: the official schemas `api.proto` and `types.proto` (unmodified, from the Star Citizen
  SDK, see `src/SignalThread.Orbit/Protos/README.md`) and the C# that Grpc.Tools generates from them,
  compiled into the same assembly as `Sc.Game.Telemetry.V1`. Licensed by Roberts Space Industries under
  the Star Citizen Developer Terms and Licence.

nuget.org can't show a `LicenseRef-` expression, so the package's licence is the file `LICENSE.txt`,
built from `src/SignalThread.Orbit/PACKAGE-LICENSE.txt`: our MIT text, then the full Developer Terms.
The package also carries the unmodified `.proto` files and the terms text under `licenses/`. `dotnet pack`
fails if `PACKAGE-LICENSE.txt` stops containing the current terms file verbatim, so a schema/terms update
can't ship a stale licence.

The `GameLog` part contains no RSI material (it only recognises text patterns in a log file the game
writes on the player's PC), so its code is plain MIT. It ships in the same assembly as the schemas though, so
the package as a whole carries both licences.

## Your obligations if you build on SignalThread.Orbit

Anyone who uses the package receives the schema part directly from RSI under the Developer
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
  `ScGameActions` is the only part that sends anything; call it from user input only. (s.4)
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

Only the schemas and generated code carry these terms, and our own code is MIT. The two ship in one assembly
though, so in practice the rules above apply to every application that uses SignalThread.Orbit.

## Errors

The libraries don't log. A client returns a result that says what went wrong, and a failure it recovers from by itself is
also written to a [`DiagnosticListener`](https://learn.microsoft.com/dotnet/api/system.diagnostics.diagnosticlistener)
named `SignalThread`, as the event `SignalThread.Fault` with a `KeyValuePair<string, Exception>`: where it happened and
what was thrown. Nothing is written unless an application subscribes. API keys and the telemetry passphrase are never in
it. `src/Nexus.Core/Telemetry/LibraryFaultListener.cs` is a complete subscriber.

## Releasing

`.github/workflows/libraries.yml` runs on a tag, one library at a time, each with its own version:

```sh
git tag elite-lib-v0.1.0-preview.1 && git push origin elite-lib-v0.1.0-preview.1   # SignalThread.Elite
git tag orbit-lib-v0.1.0-preview.1 && git push origin orbit-lib-v0.1.0-preview.1   # SignalThread.Orbit
```

The tag must point at a commit on `main`. The workflow runs that library's tests, packs it with the version from
the tag and uploads the `.nupkg`/`.snupkg` as a workflow artifact. The publish job then waits for approval and
pushes them to nuget.org. A manual run packs only and never publishes. A published id or version can be unlisted
but not deleted or renamed.

### One-time setup

Publishing uses nuget.org [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing), so
there is no API key to store or renew.

1. On GitHub, **Settings → Environments → New environment**, named `nuget`:
   - **Required reviewers**: the maintainer. Leave **Prevent self-review** off if they also push the tags.
   - **Deployment branches and tags**: selected, with the tag rules `elite-lib-v*` and `orbit-lib-v*`.
   - **Environment variables**: `NUGET_USER`, the nuget.org profile name (not the email address).
2. On nuget.org, **username → Trusted Publishing**, add a policy:
   - Repository owner `Signal-Thread`, repository `EDNexus`, workflow file `libraries.yml`, environment `nuget`.
   - Scope: push new packages and package versions, glob pattern `SignalThread.*`.

Until `NUGET_USER` exists on the environment, the publish job fails instead of publishing without approval.

## Follow-ups

- `SignalThread.Orbit.Testing`: the in-process fake game server and frame fixtures (#385) as a separate
  package, so other developers can test without the game.
- Public API tracking (`Microsoft.CodeAnalysis.PublicApiAnalyzers`, `PublicAPI.Shipped.txt`) before 1.0.
- `net8.0` target if it turns out to be cheap.
