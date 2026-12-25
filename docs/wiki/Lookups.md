Four read-only clients. Each takes `SoftwareName` and `SoftwareVersion` in its options, as in [Getting started](Getting-started.md#use-a-service-client).

## EDSM

`EdsmClient` looks up systems and bodies on [EDSM](https://www.edsm.net). Reference: [API-Edsm](https://github.com/Signal-Thread/EDNexus/wiki/API-Edsm).

```csharp
using SignalThread.Elite.Edsm;

using var edsm = new EdsmClient(new EdsmClientOptions { SoftwareName = "MyTool", SoftwareVersion = "1.0" });

var nearby = await edsm.GetNearbySystemsAsync("Sol", radiusLy: 10);
foreach (var system in nearby.Value ?? []) Console.WriteLine($"{system.Name}: {system.DistanceLy} ly");

var bodies = await edsm.GetBodiesAsync("Sol");
foreach (var body in bodies.Value?.Bodies ?? []) Console.WriteLine($"{body.Name}: {body.SubType}");
```

`EdsmSystem.Coords` is null when EDSM has no confirmed position. `EdsmCoords.DistanceTo` gives the distance between two systems.

## EDAstro

`EdAstroClient` downloads [EDAstro](https://edastro.com)'s Galactic Exploration Catalog, about 2 MB of points of interest.

```csharp
using var edAstro = new EdAstroClient(new EdAstroClientOptions { SoftwareName = "MyTool", SoftwareVersion = "1.0" });
var places = await edAstro.GetPointsOfInterestAsync();
foreach (var place in places.Value ?? []) Console.WriteLine($"{place.Type}: {place.Name} ({place.SystemName})");
```

The catalog is always fetched whole, so cache it. Its content is community written under CC BY-NC-SA 3.0: name the source wherever you show it, and don't use it commercially.

## EliteBGS

`EliteBgsClient` reads faction influence and states from [EliteBGS](https://elitebgs.app). Reference: [API-EliteBgs](https://github.com/Signal-Thread/EDNexus/wiki/API-EliteBgs).

> **Not verified.** The names of the reply fields have not been checked against the live service.

```csharp
using SignalThread.Elite.EliteBgs;

using var bgs = new EliteBgsClient(new EliteBgsClientOptions
{
    SoftwareName = "MyTool",
    SoftwareVersion = "1.0",
    IsEnabled = () => playerOptedIn,   // optional: asked before every call
});

var sol = await bgs.GetSystemAsync("Sol");
foreach (var faction in sol.Value?.Factions ?? [])
    Console.WriteLine($"{faction.Name}: {faction.Influence:P1} {string.Join(", ", faction.ActiveStates.Select(s => s.State))}");
```

Results are cached for 15 minutes (`CacheTtl`). After a rate-limit refusal the client waits before it sends anything again, and calls in the meantime fail with `IsRateLimited` set.

## Galnet

`GalnetClient` reads the news feed. Reference: [API-Galnet](https://github.com/Signal-Thread/EDNexus/wiki/API-Galnet).

```csharp
using SignalThread.Elite.Galnet;

using var galnet = new GalnetClient(new GalnetClientOptions { SoftwareName = "MyTool", SoftwareVersion = "1.0" });
var news = await galnet.GetLatestAsync();
foreach (var article in news.Value ?? []) Console.WriteLine($"{article.Published:d} {article.Title}");
```

`Body` is plain text with the feed's HTML removed. Set `FeedUrl` for another language.
