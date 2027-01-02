`SignalThread.Elite.Inara` uses the [Inara API](https://inara.cz/elite/inara-api-docs). Reference: [API-Inara](https://github.com/Signal-Thread/EDNexus/wiki/API-Inara).

Every call needs the player's **own** API key, from their Inara settings. Store it as a secret and keep it out of logs.

## Send events

```csharp
using SignalThread.Elite.Inara;

using var inara = new InaraClient(new InaraClientOptions
{
    AppName = "MyTool",
    AppVersion = "1.0",
    IsBeingDeveloped = true,   // Inara keeps test traffic apart; false for a release
});

var commander = new InaraIdentity { ApiKey = apiKey, CommanderName = "Jameson" };
var now = DateTimeOffset.UtcNow;

var response = await inara.SendAsync(commander,
[
    InaraEvent.SetCommanderCredits(now, credits: 1_250_000),
    InaraEvent.AddCommanderTravelFSDJump(now, "Shinrarta Dezhra", jumpDistanceLy: 32.4),
    InaraEvent.Create("addCommanderFriend", now, new { commanderName = "Braben" }),   // any other event
]);

if (response.IsHardError) Console.WriteLine($"Stop sending: {response.StatusText}");         // usually a bad key
else if (response.IsTransient) Console.WriteLine($"Try again later: {response.RetryAfter}"); // nothing was recorded
else foreach (var status in response.Events) Console.WriteLine($"{status.Status} {status.StatusText}");
```

`InaraClient` only sends. It is up to you to batch events and to leave at least `InaraRateLimits.MinRequestInterval` (30 seconds) between requests for one key. Collect events and send them together, for example when the player docks.

## Read from Inara

The API has two events that return data: a commander's public profile and the recent community goals. The field names come from Inara's documentation but haven't been checked against a live reply. An unexpected reply comes back as an error, never as made-up data.

```csharp
using var reader = new InaraReadClient(
    new InaraClientOptions { AppName = "MyTool", AppVersion = "1.0", IsBeingDeveloped = true },
    isEnabled: () => playerOptedIn);

var goals = await reader.GetCommunityGoalsAsync(commander);
if (goals.HasValue)
    foreach (var goal in goals.Value!) Console.WriteLine($"{goal.Title}: tier {goal.TierReached} of {goal.TierMax}, ends {goal.Expires:g}");
else Console.WriteLine($"{goals.Status}: {goals.Message}");
```

For a profile, `HasValue` doesn't mean that the commander was found. Without an exact match Inara can answer with a profile that only comes close, so check that `CommanderName` is set:

```csharp
var profile = await reader.GetCommanderProfileAsync(commander, "Jameson");
if (profile.Value?.CommanderName is { } name) Console.WriteLine($"Found {name}: {profile.Value.InaraUrl}");
else if (profile.HasValue) Console.WriteLine($"No exact match. Close: {string.Join(", ", profile.Value!.OtherNamesFound)}");
```

`InaraReadClient` limits and caches requests itself:

- It asks `isEnabled` before each call. When that returns false it makes no request and serves nothing from the cache.
- Identical calls share one request, and results are cached. Lifetimes are in `InaraReadOptions`.
- When a refresh fails, it can return the previous value with `IsStale` set.
