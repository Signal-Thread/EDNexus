namespace EDNexus.Core.Modes;

/// <summary>Stable ids of the activity modes. Persisted in settings and on workspaces; never rename.</summary>
public static class ModeIds
{
    /// <summary>Fighting: weapons out, under attack, bounties.</summary>
    public const string Combat = "combat";
    /// <summary>Buying and selling at markets.</summary>
    public const string Trading = "trading";
    /// <summary>Colonisation deliveries and carrier hauling.</summary>
    public const string Hauling = "hauling";
    /// <summary>Scanning systems and bodies.</summary>
    public const string Exploration = "exploration";
    /// <summary>Prospecting and refining.</summary>
    public const string Mining = "mining";
    /// <summary>Sampling organics.</summary>
    public const string Exobio = "exobio";
    /// <summary>Out of the ship on a planet or settlement.</summary>
    public const string OnFoot = "onfoot";
    /// <summary>Running the commander's own fleet carrier.</summary>
    public const string Carrier = "carrier";
}

/// <summary>One activity mode as the app ships it.</summary>
/// <param name="Id">Stable id from <see cref="ModeIds"/>.</param>
/// <param name="Priority">Higher wins when several modes are active at once.</param>
/// <param name="DefaultCards">Card ids a new (or reset) mode page starts with, in order.</param>
public sealed record ModeDefinition(string Id, int Priority, IReadOnlyList<string> DefaultCards);

/// <summary>The fixed set of activity modes. Display names live in the App's resources, keyed by id.</summary>
public static class ModeCatalog
{
    /// <summary>Every mode, highest priority first.</summary>
    /// <remarks>
    /// Each mode starts with at most three cards: the ones that activity can't do without. Anything
    /// else is one tick away in the tab's "Cards on this tab" picker, so a mode page stays uncluttered.
    /// </remarks>
    public static IReadOnlyList<ModeDefinition> All { get; } = new[]
    {
        new ModeDefinition(ModeIds.Combat, 80, new[] { "ship", "bounties", "missions" }),
        new ModeDefinition(ModeIds.OnFoot, 70, new[] { "onfoot-materials", "missions", "site-surveys" }),
        new ModeDefinition(ModeIds.Exobio, 60, new[] { "exobio", "exploration-session", "ground-targets" }),
        new ModeDefinition(ModeIds.Mining, 50, new[] { "mining", "cargo", "market" }),
        new ModeDefinition(ModeIds.Carrier, 40, new[] { "carrier", "cargo", "market" }),
        new ModeDefinition(ModeIds.Hauling, 30, new[] { "colonisation", "shopping", "cargo" }),
        new ModeDefinition(ModeIds.Trading, 20, new[] { "market", "trade", "cargo" }),
        new ModeDefinition(ModeIds.Exploration, 10, new[] { "exploration-session", "survey", "route" }),
    };

    /// <summary>The mode with <paramref name="id"/>, or null.</summary>
    public static ModeDefinition? Find(string? id)
        => All.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
}
