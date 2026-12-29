`SignalThread.Elite.Journal` follows the files the game writes and publishes each event on a bus. Reference: [API-Journal](https://github.com/Signal-Thread/EDNexus/wiki/API-Journal).

## Find the folder

`JournalPaths.Resolve()` returns the first journal folder that exists, or null. It looks in these places:

1. The folder in the `EDNEXUS_JOURNAL_DIR` environment variable.
2. The game's usual folder on Windows.
3. Steam's Proton prefixes on Linux, including libraries on a Steam Deck's microSD card.

`JournalPaths.Candidates()` lists the usual folders, which helps when you have to tell the player where you looked.

## Replay, then follow

```csharp
using SignalThread.Elite.Journal;

var folder = JournalPaths.Resolve() ?? throw new InvalidOperationException("Journal folder not found");
var bus = new JournalEventBus();
bus.HandlerError += (e, ex) => Console.Error.WriteLine($"{e.Event}: {ex.Message}");

string? system = null;
bus.Subscribe("Location", e => system = e.GetString("StarSystem"));
bus.Subscribe("FSDJump", e =>
{
    system = e.GetString("StarSystem");
    if (!e.IsHistorical) Console.WriteLine($"Arrived in {system}");
});

var watcher = new JournalWatcher(folder, bus);
watcher.Error += ex => Console.Error.WriteLine(ex.Message);

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

watcher.Replay();
await watcher.RunAsync(stop.Token);
```

- `Replay()` publishes the latest journal file and the current status files. Call it once, before `RunAsync`. Its events have `IsHistorical` set, so use them to rebuild state and stay quiet: no alerts, no uploads. What the game writes after the call is live, and left to `RunAsync`.
- `RunAsync` continues where the replay ended. It polls every 250 ms unless you pass another `pollInterval`, and moves on to new journal files by itself, in order, finishing each before the next. A file that turns up with a time older than the current one, or with a name the game doesn't use (a copy), is ignored. If a file is deleted, stays unreadable for 120 polls while a newer one waits, or ends in a line the game never finished, the rest of it is skipped and `watcher.Error` tells you. Without a `Replay()` first, it starts at the end the newest file had at the first poll.
- Status files such as `Status.json`, `Cargo.json` and `Market.json` are published as events too, under the name in their `event` field (`Status`, `Cargo`, `Market`).

## Threads

The bus is synchronous. `Replay` calls your handlers on your thread, and `RunAsync` calls them on the polling thread. Marshal to the UI thread yourself, and move slow work elsewhere, because a slow handler delays the next event. A handler that throws doesn't stop the others: the exception goes to `HandlerError`.

| Subscribe with | Runs |
|---|---|
| `SubscribeAny` | First, for every event |
| `Subscribe(name, ...)` | Next, for one event name (case-insensitive) |
| `SubscribeCompleted` | Last, when all the others have seen the event. Dispose the result to unsubscribe |

`watcher.PollCompleted` is raised after each live poll. Within a poll the journal is published before the status files, so wait for this event when you need both, for example a sale and the cargo hold after it. While journal lines are waiting that can't be read yet, the status files wait too and the event isn't raised. The wait ends when the journal has been read or given up, or after 120 polls when it is the newest file that can't be read.

## Read an event

A `JournalEntry` keeps the whole event as JSON, so events the library has never heard of still come through.

```csharp
bus.Subscribe("Docked", e =>
{
    var station = e.GetString("StationName");
    var market = e.GetInt64("MarketID");              // null when missing or another type
    var economy = e.GetLocalised("StationEconomy");   // the _Localised text when there is one
    var services = e.Raw.TryGetProperty("StationServices", out var list) ? list.GetArrayLength() : 0;
    Console.WriteLine($"{station} ({market}): {economy}, {services} services");
});

bus.Subscribe("FSDJump", e => Console.WriteLine(e.Deserialize<Jump>()));

record Jump(string StarSystem, long SystemAddress, double JumpDist);
```

`Deserialize<T>` throws a `JsonException` when the event doesn't fit your type. The `Get...` methods never throw.

## Test without the game

Publish entries yourself:

```csharp
if (JournalEntry.TryParse("""{"timestamp":"3311-01-01T00:00:00Z","event":"FSDJump","StarSystem":"Sol"}""", historical: false, out var entry))
    bus.Publish(entry);
```
