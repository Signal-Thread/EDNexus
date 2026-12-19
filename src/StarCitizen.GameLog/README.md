# SignalThread.Verse.GameLog

An unofficial .NET reader for the game client's `Game.log`, for Star Citizen. It tails the text file the
game writes, turns the lines it recognises into typed events and keeps a small session state (handle,
version, shard, location, ship, contracts, quantum travel, purchases and more).

It never touches the game process: no memory reads, no injection, no network.

> This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space
> Industries or Cloud Imperium Games.

`Game.log` is a debug log, not a public API. Lines change or disappear between game patches, so every
recogniser is optional, unknown lines are ignored and nothing throws on unexpected input. For live
ship and player data, prefer the game's official telemetry service (see `SignalThread.Verse.Telemetry`).

## Quick start

```csharp
using StarCitizen.GameLog;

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

The API is experimental and may change before 1.0.

## Licence

MIT. This package contains no material from Roberts Space Industries or Cloud Imperium Games.

Star Citizen, Roberts Space Industries and Cloud Imperium are trademarks of Cloud Imperium Games.
