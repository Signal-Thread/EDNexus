# SignalThread.Elite

An unofficial .NET library for Elite Dangerous tools: a reader for the player journal, and clients for the
community services. No package dependencies. It powers [EDNexus](https://github.com/Signal-Thread/EDNexus).

Guides and the API reference: <https://github.com/Signal-Thread/EDNexus/wiki>.

| Namespace | What it does |
|---|---|
| `SignalThread.Elite.Journal` | Finds and tails the journal and the status files (`Status.json`, `Cargo.json`, `Market.json`, ...), and publishes every event on a bus. |
| `SignalThread.Elite.Eddn` | Turns journal events into EDDN messages (schemas, whitelisting, sanitising) and uploads them. |
| `SignalThread.Elite.Edsm` | Systems, bodies and nearby systems from EDSM, plus points of interest from EDAstro. |
| `SignalThread.Elite.EliteBgs` | Faction influence and background simulation states from EliteBGS. |
| `SignalThread.Elite.Galnet` | Galnet news articles. |
| `SignalThread.Elite.Inara` | Inara commander API: sending events, and rate-limited, cached reads. |
| `SignalThread.Elite.RavenColonial` | Colonisation projects and fleet carriers from Raven Colonial, and reporting deliveries and carrier cargo to it. |
| `SignalThread.Elite.Spansh` | Stations, systems, bodies and route plotting from Spansh. |

## Read the journal

```csharp
using SignalThread.Elite.Journal;

// Windows, or Steam Proton on Linux. The EDNEXUS_JOURNAL_DIR environment variable overrides the search.
var folder = JournalPaths.Resolve() ?? throw new InvalidOperationException("Journal folder not found");

var bus = new JournalEventBus();
bus.Subscribe("FSDJump", e => Console.WriteLine($"{e.Timestamp:t} jumped to {e.GetString("StarSystem")}"));
bus.HandlerError += (e, ex) => Console.Error.WriteLine($"{e.Event}: {ex.Message}");

var watcher = new JournalWatcher(folder, bus);
watcher.Replay();                    // the current session so far; these events have IsHistorical = true
using var cts = new CancellationTokenSource();
await watcher.RunAsync(cts.Token);   // then live events, until cancelled
```

Events keep their raw JSON (`JournalEntry.Raw`), so new or changed game events never break the reader. Read
fields with `GetString`, `GetInt64`, `GetLocalised` and so on, or map the whole event with `Deserialize<T>()`.

## Call a service

Every client takes your application's name and version, which it sends to the service. Use your own.

```csharp
using SignalThread.Elite.Edsm;

using var edsm = new EdsmClient(new EdsmClientOptions { SoftwareName = "MyTool", SoftwareVersion = "1.0" });
var result = await edsm.GetSystemAsync("Sol");
```

These services are run by the community and have their own rules and rate limits. Follow them, and ask the
player before uploading anything: EDDN is public, and Inara needs the player's own API key.

## Status

The API may change before 1.0. The EliteBGS response fields have not been checked against the live service.

## Licence

MIT. This project is unofficial: it is not affiliated with or endorsed by Frontier Developments. Elite Dangerous
is a trademark of Frontier Developments plc.
