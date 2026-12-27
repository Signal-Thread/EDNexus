`SpanshClient` queries [Spansh](https://spansh.co.uk): searches, system data and route plotting. Reference: [API-Spansh](https://github.com/Signal-Thread/EDNexus/wiki/API-Spansh).

```csharp
using SignalThread.Elite.Spansh;

using var spansh = new SpanshClient(new SpanshClientOptions { SoftwareName = "MyTool", SoftwareVersion = "1.0" });
```

## Methods

| Method | Finds |
|---|---|
| `SearchStationsAsync` | Stations that buy or sell a commodity |
| `SearchStationsByServiceAsync` | Stations that offer a service |
| `SearchSystemsAsync` | What Spansh knows about systems you name |
| `SearchSphereAsync`, `SearchNamePrefixAsync` | Systems in a sphere or with a name prefix, in pages |
| `SearchBodiesAsync` | Bodies by class |
| `GetSystemDumpAsync` | One system and all its known bodies |
| `PlotRouteAsync` | Neutron highway route |
| `PlotGalaxyRouteAsync` | Route without neutron boosts, from the ship's real drive figures |
| `PlotFleetCarrierRouteAsync` | Carrier route with tritium use |
| `PlotTradeRouteAsync` | A chain of profitable trades |
| `PlotRoadToRichesAsync`, `PlotExobiologyRouteAsync`, `PlotTouristRouteAsync` | Survey and sightseeing routes |

> **Not all of this is verified.** Spansh documents little of its API. `PlotTradeRouteAsync`, `SearchSystemsAsync`, `SearchSphereAsync` and `SearchNamePrefixAsync` were checked against the live service in December 2026. The other methods are tested with sample replies only. The least certain are road to riches, exobiology, tourist, body and service searches.

## Where to sell

```csharp
var result = await spansh.SearchStationsAsync(new SpanshStationQuery
{
    CommodityName = "Gold",
    ReferenceSystem = "Sol",
    WantsDemand = true,   // stations that buy it; false for stations that sell it
});

foreach (var station in result.Stations)   // nearest first; empty when the call failed
{
    var gold = station.Commodities.FirstOrDefault(c => c.Name == "Gold");
    Console.WriteLine($"{station.StationName}, {station.SystemName}: {gold?.SellPrice} cr, {station.DistanceLy:0.#} ly");
}
if (!result.IsOk) Console.WriteLine(result.Error);
```

`MarketUpdated` says how old the prices are.

## Plot a route

```csharp
var route = await spansh.PlotRouteAsync(new SpanshRouteQuery { From = "Sol", To = "Colonia", RangeLy = 60 });
foreach (var stop in route.Waypoints)
    Console.WriteLine($"{stop.System}: {stop.Jumps} jumps{(stop.IsNeutron ? ", supercharge" : "")}");
```

Spansh plots a route as a background job, and the client polls until it is done. A long route can take minutes: by default it polls every 2 seconds and gives up after 90 tries (`RoutePollInterval`, `RoutePollAttempts`). Pass a cancellation token so that the player can stop waiting.

`PlotGalaxyRouteAsync` needs the figures of the ship's frame shift drive, which you work out from the journal's `Loadout` event.

## Page through systems

```csharp
for (var page = 0; page * SpanshClient.MaxRegionPageSize < SpanshClient.MaxRegionResults; page++)
{
    var found = await spansh.SearchSphereAsync("Sol", radiusLy: 30, page);
    if (!found.IsOk || found.Systems.Count == 0) break;
    foreach (var system in found.Systems) Console.WriteLine(system.Name);
}
```

Spansh returns at most 500 systems a page and 10,000 a search. Use a smaller sphere if you need more.
