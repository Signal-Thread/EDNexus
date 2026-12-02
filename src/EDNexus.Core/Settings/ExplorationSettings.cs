namespace EDNexus.Core.Settings;

/// <summary>Options for the Exploration card.</summary>
public sealed class ExplorationSettings
{
    /// <summary>
    /// When true (the default), arriving in a system looks its bodies up on Spansh so the card can list
    /// and value bodies you haven't scanned yet. That sends the system's address to a third-party service;
    /// turn it off to keep the card to your own scans.
    /// </summary>
    public bool LookupSystemBodies { get; set; } = true;
}
