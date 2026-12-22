# SignalThread.Orbit

An unofficial .NET library for tools that work with Star Citizen. Two parts:

- **`SignalThread.Orbit.Telemetry`**: a client for the local game telemetry service that the game client
  serves (`sc.game.telemetry.v1`, plaintext gRPC on `127.0.0.1:2942`).
- **`SignalThread.Orbit.GameLog`**: a reader that turns the game client's `Game.log` into typed events and a
  small session state.

> This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space
> Industries or Cloud Imperium Games.

# Telemetry

- Passphrase authentication (`authorization: Bearer <passphrase>`), as the game requires since Alpha 5.0
- Finds the passphrase the game saved in the player's profile, re-read before every connection attempt
- Reconnects with back-off, reports a player-readable status and last error
- Merges the stream into a snapshot and raises an event per frame
- `ScTelemetryClient` is read-only: it calls `TelemetryStream` only.
- `ScGameActions` (separate, opt-in): lists the actions the running game allows and presses one when the
  player asks, with client-side guards (see [Game actions](#game-actions)).

## Before you start

The player turns telemetry on in the game: Options > Comms, FOIP, VR & Head Tracking >
**Game Telemetry: Yes**. The game then saves a passphrase in the player's profile under the game's
channel folder, `<channel>\USER\Client\<n>\Profiles\default\attributes.xml` (row
`GameTelemetryPassphrase`). Without the right passphrase the game answers `UNAUTHENTICATED`.

## Quick start

```csharp
using SignalThread.Orbit.Telemetry;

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

## Game actions

`ScGameActions` calls `ListTriggerableActions` and `TriggerGameAction`. The game accepts them only while the
player has **Game Telemetry Actions: Yes** in the same options tab (off by default; otherwise the call fails
and the result is `ActionsDisabledInGame`).

```csharp
using var actions = new ScGameActions(passphrase: () => ScPassphraseLocator.Find(channels));
var list = await actions.ListAsync();               // name, category, holdable
// ...later, in the handler of a button the player clicked:
var result = await actions.TriggerAsync("v_lights"); // result.Outcome, result.Message
```

Call `TriggerAsync` **only from a deliberate player input** (a click, a key the player bound): never from a
telemetry update, an alert, a timer or a loop (Developer Terms §4). The client refuses, without sending:
an action the running game did not list (`NotListed`), the same action again within 200 ms or while a hold
of it is pending (`RateLimited`), and a hold on an action that is not holdable (`HoldNotAllowed`). Holds are
clamped to 10 s. Every `TriggerGameActionStatus` and passphrase refusal maps to a `ScActionOutcome`.
`ScActionMirror.For` reads the state an action toggles (lights, gear, doors...) from a snapshot, for display.

`ScTelemetryProbe.ProbeAsync` checks once whether a telemetry service answers, without running the client. The schema types generated
from the official `.proto` files are public in the `Sc.Game.Telemetry.V1` namespace if you need the raw
frames.

# Game.log

`GameLogTailer` tails the text file the game writes, and `StarCitizenSession` keeps what it says: handle, version,
shard, location, ship, contracts, quantum travel, purchases and more. It never touches the game process: no memory
reads, no injection, no network.

`Game.log` is a debug log, not a public API. Lines change or disappear between game patches, so every
recogniser is optional, unknown lines are ignored and nothing throws on unexpected input. For live
ship and player data, prefer the telemetry client.

```csharp
using SignalThread.Orbit.GameLog;

// Newest Game.log across the usual install folders and channels (LIVE, PTU, ...),
// or the path in the STARCITIZEN_GAMELOG environment variable.
var path = GameLogPaths.Resolve() ?? throw new InvalidOperationException("Game.log not found");

var session = new StarCitizenSession();
session.Changed += e => Console.WriteLine($"{e} -> {session.Location} / {session.CurrentShip}");

// Follow the file as the game writes it (handles the game starting a new log).
var tailer = new GameLogTailer(path);
using var cts = new CancellationTokenSource();
await tailer.RunAsync(session.Apply, TimeSpan.FromSeconds(1), cts.Token);
```

Read a finished log in one go with `GameLogTailer.ReadAll(path)`, or feed lines yourself with
`GameLogParser.Feed(line)` and `Flush()`.

# Status

The API is experimental and will change before 1.0.

# Rules for applications that use this package

The `.proto` files and the code generated from them are licensed by Roberts Space Industries under the
Star Citizen Developer Terms and Licence, and you receive that part of the package directly from RSI.
In short: keep your tool and all its features free, use it only for Star Citizen, keep telemetry on
the player's device unless the player opts in to a documented transfer, and send game actions only
when the player deliberately initiates them, never from a telemetry update or a timer. Read the full
terms in `LICENSE.txt` in this package and the summary at
<https://github.com/Signal-Thread/EDNexus/blob/main/docs/libraries.md>.

# Licence

`MIT AND LicenseRef-StarCitizen-Developer-Terms`: our code is MIT, the schemas and generated code are
under the Star Citizen Developer Terms. Both texts are in `LICENSE.txt`; the unmodified schemas and the
terms are also under `licenses/` in the package.

Star Citizen, Roberts Space Industries and Cloud Imperium are trademarks of Cloud Imperium Games.
