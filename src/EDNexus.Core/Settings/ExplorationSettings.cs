namespace EDNexus.Core.Settings;

/// <summary>Options for the Exploration card.</summary>
public sealed class ExplorationSettings
{
    /// <summary>
    /// When true (the default), arriving in a system looks its bodies up on Spansh so the card can list
    /// and value bodies you haven't scanned yet, and the next systems on the in-game and plotted routes
    /// are looked up to flag undiscovered ones. That sends system addresses and names to a third-party
    /// service; turn it off to keep the cards to your own scans and stop all of that traffic.
    /// </summary>
    public bool LookupSystemBodies { get; set; } = true;
}
