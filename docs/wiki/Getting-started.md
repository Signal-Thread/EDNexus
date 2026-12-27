SignalThread.Elite targets **.NET 10** and has no package dependencies. The API may change before 1.0.

## Add it to your project

The package is not on nuget.org yet, so build it from source. The repository has a submodule that the library needs:

```sh
git clone --recurse-submodules https://github.com/Signal-Thread/EDNexus.git
```

Then either reference the project:

```sh
dotnet add MyTool.csproj reference EDNexus/src/SignalThread.Elite/SignalThread.Elite.csproj
```

or pack it into a folder and use that folder as a package source:

```sh
dotnet pack EDNexus/src/SignalThread.Elite -c Release -o ./packages
dotnet add MyTool.csproj package SignalThread.Elite --version 0.1.0-dev --source "$PWD/packages"
```

A local pack is always `0.1.0-dev`. Pass `-p:Version=...` to give it another version, because NuGet caches a version it has already seen.

## First program

This prints the systems you jump to, starting with the current session:

```csharp
using SignalThread.Elite.Journal;

var folder = JournalPaths.Resolve() ?? throw new InvalidOperationException("Journal folder not found");

var bus = new JournalEventBus();
bus.Subscribe("FSDJump", e => Console.WriteLine($"{e.Timestamp:t} {e.GetString("StarSystem")}"));

var watcher = new JournalWatcher(folder, bus);
watcher.Replay();
await watcher.RunAsync(CancellationToken.None);
```

## Use a service client

All the clients are set up the same way. An options object names **your** application, which the client sends to the service:

```csharp
using SignalThread.Elite.Edsm;

using var edsm = new EdsmClient(new EdsmClientOptions { SoftwareName = "MyTool", SoftwareVersion = "1.0" });

var result = await edsm.GetSystemAsync("Sol");
if (!result.IsOk) Console.WriteLine($"EDSM failed: {result.Error}");
else if (result.Value is null) Console.WriteLine("EDSM doesn't know that system");
else Console.WriteLine($"{result.Value.Name} is at {result.Value.Coords}");
```

- Create one client and keep it. Every client can be reused, and disposing it releases its connections.
- The optional `http` parameter takes your own `HttpClient`, for example from `IHttpClientFactory` or with a fake handler in tests. You then own it and dispose it.
- `BaseUrl`, `Endpoint` and similar options exist so that tests can point at a local server.
- Service failures come back in the result instead of being thrown. See [Results and errors](Results-and-errors.md).

## Be a good guest

The community runs these services for free. Follow each one's rules and rate limits, cache what you can, and identify your own tool rather than EDNexus. Ask the player before you upload anything: EDDN data is public, and Inara and Raven Colonial record data under the player's name.
