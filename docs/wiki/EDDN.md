`SignalThread.Elite.Eddn` turns journal events into messages for the [Elite Dangerous Data Network](https://github.com/EDCD/EDDN) and uploads them. Reference: [API-Eddn](https://github.com/Signal-Thread/EDNexus/wiki/API-Eddn).

Three types work together:

- `EddnState` remembers what messages need and single events leave out: the commander, the game version and the current location.
- `EddnJournalTransformer` picks the schema, removes private and localised fields, adds the location, and drops anything it can't make valid.
- `EddnUploader` sends messages in the background, one at a time.

## Upload live events

```csharp
using System.Text.Json;
using SignalThread.Elite.Eddn;
using SignalThread.Elite.Journal;

var options = new EddnClientOptions
{
    SoftwareName = "MyTool",
    SoftwareVersion = "1.0",
    UseTestSchemas = true,   // listeners ignore test messages; turn it off for a release
};
var state = new EddnState();
var transformer = new EddnJournalTransformer(options);
await using var uploader = new EddnUploader(options);
uploader.Completed += r => { if (!r.Success) Console.Error.WriteLine($"{r.SchemaRef}: {r.Error}"); };

var bus = new JournalEventBus();
var signals = new List<JsonElement>();
bus.SubscribeAny(e =>
{
    state.Observe(e.Raw);                 // every event, historical ones too
    if (e.IsHistorical) return;

    if (e.Event == "FSSSignalDiscovered") // EDDN wants a run of these as one message
    {
        signals.Add(e.Raw);
        return;
    }
    if (signals.Count > 0)
    {
        if (transformer.TransformFssSignals(signals, state) is { } run) uploader.Enqueue(run);
        signals.Clear();
    }
    if (transformer.Transform(e.Raw, state) is { } message) uploader.Enqueue(message);
});

var watcher = new JournalWatcher(JournalPaths.Resolve()!, bus);
watcher.Replay();
await watcher.RunAsync(CancellationToken.None);
```

Two details matter:

- **Call `Observe` before `Transform`**, with every event and including the replayed ones. Otherwise the first live events have no location and are dropped.
- **`Transform` returns null** for events that EDDN doesn't take and for data it can't complete. That is normal, not an error.

A run of signals is held back until the next other event arrives, because the game can write the signals before the event that says where you are. EDNexus also sends it after a short wait.

## What the uploader does

| Situation | Result |
|---|---|
| 400 or 426 | The message is rejected for good and dropped |
| Any other failure | One retry, after `RetryDelay` (1 minute) or the server's `Retry-After`. Other messages don't wait for it |
| More than `MaxQueueLength` (200) waiting | The oldest is dropped |
| Waited longer than `MaxMessageAge` (15 minutes) | Dropped, because EDDN wants fresh data |
| Disposed | The queue gets `DisposeGrace` (1.5 s) to empty, then sending is cancelled |

`Completed` reports every attempt and every dropped message. `EnqueueBacklog` queues older data, which is sent slowly and only while nothing live is waiting. It has no age limit.

### When the player switches it off

Set `MaySend` to a function that returns whether uploading is allowed; the uploader asks it right before every request. Then call `CancelPending` when the answer changes. It drops everything still waiting, cancels a request under way, and reports each message through `Completed` with `Cancelled` set. `OutcomeUnknown` is also set if the request had already started.

```csharp
uploader.MaySend = _ => settings.ShareWithEddn;
// ... and when the player switches it off:
uploader.CancelPending();
```

If you collect signals into runs, send the run you hold before you pass `EddnState.Observe` an event for which `EddnState.IsLogin` is true. The next events may belong to another commander.

## Before you release

- Ask the player first. EDDN data is public.
- Set `UseTestSchemas` in development builds. Data from beta and alpha game versions uses the test schemas automatically.
- Change `SoftwareVersion` when the content of your messages changes.
