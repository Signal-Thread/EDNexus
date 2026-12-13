using System.Text.Json.Nodes;
using EDNexus.Core.Factions;

namespace EDNexus.Core.Dev;

/// <summary>
/// Developer-mode sample for the Factions card: a <c>Location</c> in a populated system in the game's
/// own shape (<c>Factions</c> with influence and active/pending/recovering states, <c>SystemFaction</c>,
/// and sometimes <c>Conflicts</c>). Half the time an earlier <c>Location</c> in the same system with
/// slightly different influences comes first, so the card's trend column has a snapshot to compare
/// against. <c>Location</c> rather than <c>FSDJump</c>, so the sample adds no jump to the exploration
/// and session tallies.
/// </summary>
/// <remarks>
/// The faction names for a system come from <see cref="SampleFactionPool"/>, which the offline EliteBGS
/// stand-in (<see cref="SampleFactionInfluenceSource"/>) shares, so the merge is exercised too.
/// </remarks>
public sealed class FactionsSampleSource : JournalSampleSource
{
    public override string CardKey => "factions";
    public override string DisplayName => "Factions";

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var system = Pick(rng, SamplePools.Systems);
        var address = SampleFactionPool.AddressOf(system);
        var names = SampleFactionPool.For(system);
        var influences = SampleFactionPool.Influences(rng, names.Count);
        var controlling = names[Array.IndexOf(influences, influences.Max())];
        var lines = new List<string>();

        // An earlier snapshot with different figures, so there is a trend to show. Stamped like the
        // rest (no backdating): a timestamp running backwards would confuse the session tracking.
        if (rng.Next(2) == 0)
        {
            var earlier = SampleFactionPool.Nudge(rng, influences);
            lines.Add(Arrival(rng, system, address, names, earlier, controlling, conflicts: false));
        }
        lines.Add(Arrival(rng, system, address, names, influences, controlling, conflicts: rng.Next(3) == 0));
        return lines;
    }

    private static string Arrival(Random rng, string system, long address, IReadOnlyList<string> names, double[] influences,
        string controlling, bool conflicts) => Event("Location", o =>
    {
        o["StarSystem"] = system;
        o["SystemAddress"] = address;
        o["StarPos"] = new JsonArray(rng.Next(-500, 500), rng.Next(-100, 100), rng.Next(-500, 500));
        o["Docked"] = false;
        var factions = new JsonArray();
        for (var i = 0; i < names.Count; i++)
        {
            var f = new JsonObject
            {
                ["Name"] = names[i],
                ["FactionState"] = "None",
                ["Government"] = Pick(rng, SampleFactionPool.Governments),
                ["Influence"] = Math.Round(influences[i], 6),
                ["Allegiance"] = Pick(rng, SampleFactionPool.Allegiances),
                ["Happiness"] = "$Faction_HappinessBand2;",
                ["Happiness_Localised"] = "Happy",
                ["MyReputation"] = Math.Round(rng.NextDouble() * 200 - 100, 2),
            };
            if (rng.Next(100) < 45)
                f["ActiveStates"] = new JsonArray(new JsonObject { ["State"] = Pick(rng, SampleFactionPool.States) });
            if (rng.Next(100) < 35)
                f["PendingStates"] = new JsonArray(new JsonObject { ["State"] = Pick(rng, SampleFactionPool.States), ["Trend"] = 0 });
            if (rng.Next(100) < 25)
                f["RecoveringStates"] = new JsonArray(new JsonObject { ["State"] = Pick(rng, SampleFactionPool.States), ["Trend"] = 0 });
            factions.Add(f);
        }
        o["Factions"] = factions;
        o["SystemFaction"] = new JsonObject { ["Name"] = controlling };
        if (conflicts && names.Count >= 2)
        {
            o["Conflicts"] = new JsonArray(new JsonObject
            {
                ["WarType"] = Pick(rng, new[] { "war", "civilwar", "election" }),
                ["Status"] = "active",
                ["Faction1"] = new JsonObject { ["Name"] = names[0], ["Stake"] = "", ["WonDays"] = rng.Next(0, 4) },
                ["Faction2"] = new JsonObject { ["Name"] = names[1], ["Stake"] = "", ["WonDays"] = rng.Next(0, 4) },
            });
        }
    });
}

/// <summary>
/// The fabricated factions developer mode uses. A system's faction names are a stable function of its
/// name, so the sample journal and the offline EliteBGS stand-in agree on who is there.
/// </summary>
public static class SampleFactionPool
{
    private static readonly string[] Prefixes = { "Alliance of", "Movement for", "Partnership of", "Crimson Order of", "Free", "United", "Jet Raiders of", "Workers of" };
    private static readonly string[] Suffixes = { "Corp", "Party", "Union", "Syndicate", "Collective", "Bureau", "Industries", "Guard" };

    /// <summary>Government types as the journal spells them.</summary>
    public static readonly string[] Governments = { "Corporate", "Democracy", "Dictatorship", "Feudal", "Patronage", "Cooperative", "Confederacy", "Anarchy" };

    /// <summary>Allegiances as the journal spells them.</summary>
    public static readonly string[] Allegiances = { "Federation", "Empire", "Alliance", "Independent" };

    /// <summary>States as the journal spells them.</summary>
    public static readonly string[] States = { "Boom", "Bust", "War", "CivilWar", "Election", "Expansion", "Retreat", "Investment", "PublicHoliday", "Outbreak", "Lockdown", "CivilLiberty" };

    /// <summary>Four to seven faction names for <paramref name="system"/>, always the same ones.</summary>
    public static IReadOnlyList<string> For(string system)
    {
        var seed = StableHash(system);
        var rng = new Random((int)(seed & 0x7fffffff));
        var count = 4 + rng.Next(4);
        var names = new List<string>();
        while (names.Count < count)
        {
            var name = rng.Next(3) == 0
                ? $"{system} {Suffixes[rng.Next(Suffixes.Length)]}"
                : $"{Prefixes[rng.Next(Prefixes.Length)]} {system}";
            if (!names.Contains(name)) names.Add(name);
        }
        return names;
    }

    /// <summary>A fabricated, stable system address for <paramref name="system"/>.</summary>
    public static long AddressOf(string system) => (long)(StableHash(system) % (1UL << 40)) + 1;

    /// <summary><paramref name="count"/> random influences that sum to 1.</summary>
    public static double[] Influences(Random rng, int count)
    {
        var raw = Enumerable.Range(0, count).Select(_ => 0.02 + rng.NextDouble()).ToArray();
        var sum = raw.Sum();
        return raw.Select(v => v / sum).ToArray();
    }

    /// <summary>The same influences moved a few points each way, renormalised to sum to 1.</summary>
    public static double[] Nudge(Random rng, double[] influences)
    {
        var moved = influences.Select(v => Math.Max(0.005, v + (rng.NextDouble() - 0.5) * 0.06)).ToArray();
        var sum = moved.Sum();
        return moved.Select(v => v / sum).ToArray();
    }

    private static ulong StableHash(string s)
    {
        // FNV-1a: string.GetHashCode is randomised per process.
        var h = 14695981039346656037UL;
        foreach (var c in s.ToLowerInvariant()) { h ^= c; h *= 1099511628211UL; }
        return h;
    }
}

/// <summary>
/// An offline EliteBGS stand-in for developer mode, so the card's enrichment and failure states can be
/// exercised without the network. It knows every system by its <see cref="SampleFactionPool"/> factions,
/// with influences of its own, older than the journal, and pending states the journal may not show.
/// Systems in <see cref="UnavailableSystems"/> fail as EliteBGS does when it is down.
/// </summary>
public sealed class SampleFactionInfluenceSource : IFactionInfluenceSource
{
    /// <summary>Systems the stand-in answers with a failure, so the "EliteBGS unavailable" state shows.</summary>
    public static readonly IReadOnlySet<string> UnavailableSystems =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Maia", "Colonia" };

    /// <inheritdoc />
    public string SourceName => "EliteBGS (dev)";

    /// <inheritdoc />
    public Task<FactionLookupResult> GetSystemAsync(string systemName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(systemName))
            return Task.FromResult(new FactionLookupResult(FactionLookupStatus.NotFound));
        if (UnavailableSystems.Contains(systemName))
            return Task.FromResult(new FactionLookupResult(FactionLookupStatus.Unavailable, Error: "HTTP 500 (sample)"));

        var names = SampleFactionPool.For(systemName);
        var rng = new Random(systemName.Length * 7919 + DateTime.UtcNow.DayOfYear);
        var influences = SampleFactionPool.Influences(rng, names.Count);
        var controlling = names[Array.IndexOf(influences, influences.Max())];
        var factions = names.Select((n, i) => new FactionStanding(
            n, influences[i], null, null, null, null,
            Array.Empty<FactionStateEntry>(),
            rng.Next(3) == 0 ? new[] { new FactionStateEntry(FactionStateEntry.Canonical(SampleFactionPool.States[rng.Next(SampleFactionPool.States.Length)])!, 1) } : Array.Empty<FactionStateEntry>(),
            Array.Empty<FactionStateEntry>(),
            n == controlling, null, FactionDataSource.EliteBgs)).ToList();
        var report = new FactionReport(systemName.Trim(), null, DateTimeOffset.UtcNow.AddHours(-6), controlling,
            factions.AsReadOnly(), Array.Empty<FactionConflictInfo>());
        return Task.FromResult(new FactionLookupResult(FactionLookupStatus.Found, report));
    }
}

/// <summary>Answers from the offline sample while developer mode is on, and from EliteBGS otherwise.</summary>
public sealed class DevSwitchingFactionInfluenceSource(IFactionInfluenceSource live, IFactionInfluenceSource sample, Func<bool> devMode)
    : IFactionInfluenceSource
{
    /// <inheritdoc />
    public string SourceName => devMode() ? sample.SourceName : live.SourceName;

    /// <inheritdoc />
    public Task<FactionLookupResult> GetSystemAsync(string systemName, CancellationToken ct = default)
        => (devMode() ? sample : live).GetSystemAsync(systemName, ct);
}
