`RavenColonialClient` reads colonisation projects and fleet carriers from [Raven Colonial](https://ravencolonial.com), and reports deliveries to it. Reference: [API-RavenColonial](https://github.com/Signal-Thread/EDNexus/wiki/API-RavenColonial).

## Read a project

```csharp
using SignalThread.Elite.RavenColonial;

using var raven = new RavenColonialClient(new RavenColonialClientOptions { SoftwareName = "MyTool", SoftwareVersion = "1.0" });

// From the journal, while docked at a construction depot.
var found = await raven.GetProjectForDepotAsync(systemAddress, marketId);
if (found.Value is { } project)
{
    Console.WriteLine($"{project.BuildName}: {project.SumRemaining} t to go");
    foreach (var (commodity, tons) in project.Remaining) Console.WriteLine($"  {commodity}: {tons}");
}
```

You can also look up a project by id (`GetProjectAsync`), the projects in a system (`GetSystemProjectsAsync`), one carrier (`GetCarrierAsync`) and a commander's carriers (`GetCommanderCarriersAsync`). `RavenBuildId.TryParse` takes an id out of whatever the player pasted, a link included.

## Report a delivery

```csharp
var receipt = await raven.ContributeAsync(buildId, commanderName, new Dictionary<string, int> { ["steel"] = 720 });
```

Spell commodities as the project's `Remaining` keys do.

> `ContributeAsync` needs no login, so Raven Colonial believes whatever name you send. Report only the player's own deliveries, only after they opted in, and only once each.

## Report carrier cargo

```csharp
using var noRedirects = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
using var carriers = new RavenColonialClient(
    new RavenColonialClientOptions { SoftwareName = "MyTool", SoftwareVersion = "1.0" }, noRedirects);

var update = await carriers.PatchCarrierCargoAsync(carrierMarketId, apiKey,
    new Dictionary<string, int> { ["steel"] = 100, ["titanium"] = -40 });   // added and removed
if (update.StatusCode is 401 or 403) Console.WriteLine("Raven Colonial refused the API key");
```

This call sends the player's API key in a header. Give the client an `HttpClient` that doesn't follow redirects, as above, or a redirect could carry the key to another site. `Totals` in the reply is what Raven says the carrier holds now. If it differs from what you expected, another tool may be reporting the same cargo.
