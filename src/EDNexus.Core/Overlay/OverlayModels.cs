namespace EDNexus.Core.Overlay;

/// <summary>
/// One line of the overlay's colonisation panel: an outstanding commodity and how much of it is
/// still needed after accounting for what is already in the hold.
/// </summary>
public sealed record OverlayShortfallLine(string Name, int Remaining);

/// <summary>Which part of a fleet-carrier jump the overlay's carrier line is counting down.</summary>
public enum OverlayCarrierPhase
{
    /// <summary>A jump is booked and has not left yet: <see cref="OverlayCarrierStatus.Remaining"/> is the time to departure.</summary>
    JumpScheduled,

    /// <summary>The carrier has jumped and cannot book another yet: <see cref="OverlayCarrierStatus.Remaining"/> is the cooldown left.</summary>
    Cooldown,
}

/// <summary>
/// The overlay's carrier line, as data rather than text so the window can word (and later translate) it.
/// </summary>
/// <param name="Phase">Whether this counts down to departure or through the post-jump cooldown.</param>
/// <param name="Destination">The system the carrier is booked to, while <see cref="OverlayCarrierPhase.JumpScheduled"/>; null in cooldown.</param>
/// <param name="Remaining">Time left in the phase, whole seconds. Null when a booked jump carried no departure time.</param>
public sealed record OverlayCarrierStatus(OverlayCarrierPhase Phase, string? Destination, TimeSpan? Remaining);

/// <summary>
/// Everything the in-game overlay shows, computed fresh each tick from live state. Immutable so the
/// overlay window (and tests) can compare one snapshot to the next without racing the engine thread
/// that produces it.
/// </summary>
/// <param name="StarSystem">The system the commander is currently in, or null before the first Location/FSDJump.</param>
/// <param name="NextJumpSystem">The next waypoint on the plotted route, or null when no route is active.</param>
/// <param name="FuelMain">Main tank fuel, in tonnes, or null while the game has not reported it.</param>
/// <param name="FuelCapacity">Main tank capacity, in tonnes. 0 means unknown (no Loadout seen yet).</param>
/// <param name="BioSignalBody">Name of the body the commander is currently at, if it carries biological signals.</param>
/// <param name="BioSignalCount">Biological signal count for <paramref name="BioSignalBody"/>. 0 when none/unknown.</param>
/// <param name="ColonisationShortfalls">Worst-shortfall-first outstanding commodities for the active construction site.</param>
/// <param name="BioSignalDetail">
/// One exobiology hint: the sample run in progress and how far to move before the next sample, or
/// the richest predicted species here with its sample distance. Null when there is nothing to add.
/// </param>
/// <param name="Carrier">The fleet-carrier jump countdown or post-jump cooldown, or null when neither is running.</param>
/// <param name="CreditsPerHour">
/// This session's net credits per hour, or null when the commander has not switched the line on, no
/// session is in progress, or there is not enough active time for a rate yet.
/// </param>
/// <param name="Ammo">The low-ammunition warning while docked, or null when there is none.</param>
public sealed record OverlayContent(
    string? StarSystem,
    string? NextJumpSystem,
    double? FuelMain,
    double FuelCapacity,
    string? BioSignalBody,
    int BioSignalCount,
    IReadOnlyList<OverlayShortfallLine> ColonisationShortfalls,
    string? BioSignalDetail = null,
    OverlayCarrierStatus? Carrier = null,
    double? CreditsPerHour = null,
    Ship.AmmoWarning? Ammo = null)
{
    /// <summary>An empty snapshot — nothing known yet, shown before the engine has any state.</summary>
    public static OverlayContent Empty { get; } =
        new(null, null, null, 0, null, 0, Array.Empty<OverlayShortfallLine>(), null, null);

    /// <summary>Fuel remaining as a 0..1 fraction of capacity. 0 when either is unknown.</summary>
    public double FuelPercent => FuelMain is { } fuel && FuelCapacity > 0 ? Math.Clamp(fuel / FuelCapacity, 0, 1) : 0;

    /// <summary>True once fuel has dropped to a quarter of the tank or below.</summary>
    public bool FuelLow => FuelMain is not null && FuelCapacity > 0 && FuelPercent <= 0.25;

    /// <summary>True when the current body is known to carry at least one biological signal.</summary>
    public bool HasBioSignals => BioSignalCount > 0;

    /// <summary>True when there is an active construction site with at least one outstanding commodity.</summary>
    public bool HasColonisationShortfall => ColonisationShortfalls.Count > 0;

    /// <summary>
    /// What is worth a glance right now, as keys for <see cref="Nexus.Core.Overlay.OverlayPresence"/>: a key that
    /// was not there before brings the temporary panel up. Running figures (fuel burn, countdowns, credits per
    /// hour, how much is left to haul) are left out on purpose, or the panel would never go away.
    /// </summary>
    public IReadOnlyList<string> Cues()
    {
        var cues = new List<string>();
        if (StarSystem is { Length: > 0 }) cues.Add("system:" + StarSystem);
        if (NextJumpSystem is { Length: > 0 }) cues.Add("next:" + NextJumpSystem);
        if (FuelLow) cues.Add("fuel-low");
        if (Ammo is { } ammo) cues.Add("ammo:" + ammo.Detail);
        if (Carrier is { } carrier) cues.Add($"carrier:{carrier.Phase}:{carrier.Destination}");
        if (HasBioSignals) cues.Add("bio:" + BioSignalBody);
        if (BioSignalDetail is { Length: > 0 }) cues.Add("bio-detail:" + BioSignalDetail);
        if (HasColonisationShortfall) cues.Add("shortfall");
        return cues;
    }

    /// <summary>
    /// Whether <paramref name="other"/> would draw exactly the same overlay: every field equal, with the
    /// shortfall lines compared by value. The built-in record equality compares that list by reference,
    /// and a fresh list is built every tick, so it cannot tell an unchanged snapshot from a changed one.
    /// The overlay uses this to skip redundant updates, so an idle overlay touches nothing.
    /// </summary>
    public bool SameAs(OverlayContent? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;

        return StarSystem == other.StarSystem
            && NextJumpSystem == other.NextJumpSystem
            && FuelMain.Equals(other.FuelMain)
            && FuelCapacity.Equals(other.FuelCapacity)
            && BioSignalBody == other.BioSignalBody
            && BioSignalCount == other.BioSignalCount
            && BioSignalDetail == other.BioSignalDetail
            && Carrier == other.Carrier
            && CreditsPerHour == other.CreditsPerHour
            && Ammo == other.Ammo
            && ColonisationShortfalls.SequenceEqual(other.ColonisationShortfalls);
    }
}
