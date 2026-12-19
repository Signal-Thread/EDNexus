# SignalThread.Verse.Telemetry

An unofficial .NET client for the local game telemetry service that the game client serves, for
Star Citizen (`sc.game.telemetry.v1`, plaintext gRPC on `127.0.0.1:2942`).

- Passphrase authentication (`authorization: Bearer <passphrase>`), as the game requires since Alpha 5.0
- Finds the passphrase the game saved in the player's profile, re-read before every connection attempt
- Reconnects with back-off, reports a player-readable status and last error
- Merges the stream into a snapshot and raises an event per frame
- **Read-only.** It calls `TelemetryStream` only. It never calls `TriggerGameAction`.

> This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space
> Industries or Cloud Imperium Games.

## Before you start

The player turns telemetry on in the game: Options > Comms, FOIP, VR & Head Tracking >
**Game Telemetry: Yes**. The game then saves a passphrase in the player's profile under the game's
channel folder, `<channel>\USER\Client\<n>\Profiles\default\attributes.xml` (row
`GameTelemetryPassphrase`). Without the right passphrase the game answers `UNAUTHENTICATED`.

## Quick start

```csharp
using StarCitizen.Telemetry;

// Channel folders, e.g. the LIVE and PTU installs. Ask the player or discover them from the launcher.
string[] channels =
[
    @"C:\Program Files\Roberts Space Industries\StarCitizen\LIVE",
    @"C:\Program Files\Roberts Space Industries\StarCitizen\PTU",
];

// The passphrase source is asked before every attempt, so a passphrase the player regenerates in game
// is picked up on the next retry. A passphrase the player pasted works too:
//   var pasted = ScTelemetryPassphrase.Parse(text, out var error);
var client = new ScTelemetryClient(passphrase: () => ScPassphraseLocator.Find(channels));

client.StatusChanged += status => Console.WriteLine($"{status}: {client.LastError}");
client.SnapshotChanged += snapshot => Render(snapshot); // update your display only

using var cts = new CancellationTokenSource();
await client.RunAsync(cts.Token); // streams and reconnects until cancelled
```

`ScTelemetryProbe.ProbeAsync` checks once whether a telemetry service answers, without running the client. The schema types generated
from the official `.proto` files are public in the `Sc.Game.Telemetry.V1` namespace if you need the raw
frames.

The API is experimental and will change before 1.0 (the snapshot model is being reworked).

## Rules for applications that use this package

The `.proto` files and the code generated from them are licensed by Roberts Space Industries under the
Star Citizen Developer Terms and Licence, and you receive that part of the package directly from RSI.
In short: keep your tool and all its features free, use it only for Star Citizen, keep telemetry on
the player's device unless the player opts in to a documented transfer, and send game actions only
when the player deliberately initiates them, never from a telemetry update or a timer. Read the full
terms in `LICENSE.txt` in this package and the summary at
<https://github.com/Signal-Thread/EDNexus/blob/main/docs/sc-libraries.md>.

## Licence

`MIT AND LicenseRef-StarCitizen-Developer-Terms`: our code is MIT, the schemas and generated code are
under the Star Citizen Developer Terms. Both texts are in `LICENSE.txt`; the unmodified schemas and the
terms are also under `licenses/` in the package.

Star Citizen, Roberts Space Industries and Cloud Imperium are trademarks of Cloud Imperium Games.
