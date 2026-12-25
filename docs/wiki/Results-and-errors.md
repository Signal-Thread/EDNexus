The clients don't throw when the network, the service or its reply lets you down. They return a result that says what happened.

## Read a result

| | `IsOk` | `Value` or list | `Error` |
|---|---|---|---|
| It worked | true | The data | null |
| The service has nothing for you | true | null or empty | null |
| It failed | false | null or empty | What went wrong |

With `edsm` from [Getting started](Getting-started.md#use-a-service-client):

```csharp
var result = await edsm.GetSystemAsync(name);
var text = result switch
{
    { IsOk: false } => $"EDSM is not available: {result.Error}",
    { Value: null } => "Unknown system",
    { Value: var system } => $"{system.Name} {system.Coords}",
};
```

`Error` is for logs and diagnostics, in English. Two results are different, because they tell you more: [`InaraResponse`](https://github.com/Signal-Thread/EDNexus/wiki/API-Inara#inararesponse) and [`InaraReadResult<T>`](https://github.com/Signal-Thread/EDNexus/wiki/API-Inara#inarareadresultt), described in [Inara](Inara.md).

## What can still throw

- `OperationCanceledException`, from some methods, when you cancel the token you passed. Handle it wherever you cancel.
- `ArgumentException`, from the constructors of clients that only accept an https address.

## Retries and limits

| Client | On 429 or 503 |
|---|---|
| EDSM, EDAstro, EliteBGS, Spansh, Raven Colonial | Retries once when the server asks for a wait of at most `MaxRetryAfter` (5 seconds) |
| EDDN uploader | Retries once, see [EDDN](EDDN.md#what-the-uploader-does) |
| Inara | Never retries. The result says when to try again, if Inara did |
| Galnet | Never retries |

Spacing out your own calls is your job, except in `InaraReadClient`, which has its own limiter.

## Log failures

The library doesn't log. Failures that it handles are written to a [`DiagnosticListener`](https://learn.microsoft.com/dotnet/api/system.diagnostics.diagnosticlistener) named `SignalThread`, as the event `SignalThread.Fault`. The payload says where it happened and what was thrown, and never contains an API key. This class sends them to your log:

```csharp
using System.Diagnostics;

sealed class LibraryFaults(Action<string, Exception> log) : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
{
    public void OnNext(DiagnosticListener listener)
    {
        if (listener.Name == "SignalThread") listener.Subscribe(this);
    }

    public void OnNext(KeyValuePair<string, object?> e)
    {
        if (e is { Key: "SignalThread.Fault", Value: KeyValuePair<string, Exception> fault }) log(fault.Key, fault.Value);
    }

    public void OnCompleted() { }
    public void OnError(Exception error) { }
}
```

Subscribe once, at startup:

```csharp
DiagnosticListener.AllListeners.Subscribe(new LibraryFaults((where, ex) => Console.Error.WriteLine($"{where}: {ex.Message}")));
```
