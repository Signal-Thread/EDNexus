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

/// <summary>How an overlay panel row is drawn: which theme colour, and whether it stands out.</summary>
public enum OverlayEmphasis
{
    /// <summary>Ordinary text.</summary>
    Normal,

    /// <summary>Secondary, de-emphasised text.</summary>
    Dim,

    /// <summary>All is well (a full gauge, a safe zone).</summary>
    Good,

    /// <summary>Worth a glance (a minor warning, a gauge getting low).</summary>
    Warning,

    /// <summary>Needs attention now (a major warning, a gauge nearly empty).</summary>
    Bad,

    /// <summary>A transient alert line, drawn bold so it catches the eye.</summary>
    Alert,
}

/// <summary>
/// One row of a generic <see cref="OverlayPanel"/>: a line of text, or a labelled gauge when
/// <see cref="Fraction"/> is set.
/// </summary>
/// <param name="Text">The line's text, or the gauge's label.</param>
/// <param name="Emphasis">How the row (or the gauge's fill) is coloured.</param>
/// <param name="Fraction">For a gauge, how full it is, 0..1 (clamped when drawn); null for a text line.</param>
/// <param name="Value">For a gauge, the reading shown beside it (e.g. "72%"); null for a text line.</param>
public sealed record OverlayPanelRow(string Text, OverlayEmphasis Emphasis = OverlayEmphasis.Normal, double? Fraction = null, string? Value = null)
{
    /// <summary>True when this row is drawn as a gauge rather than a text line.</summary>
    public bool IsGauge => Fraction is not null;
}

/// <summary>
/// A generic panel of rows the overlay draws in place of its Elite Dangerous lines. It lets another game
/// mode (Star Citizen) reuse the same window, focus rule and change detection with content of its own.
/// </summary>
/// <param name="Title">The panel's heading.</param>
/// <param name="Rows">The rows, top to bottom.</param>
public sealed record OverlayPanel(string Title, IReadOnlyList<OverlayPanelRow> Rows)
{
    /// <summary>Whether <paramref name="other"/> would draw exactly the same, rows compared by value.</summary>
    public bool SameAs(OverlayPanel? other)
        => other is not null && Title == other.Title && Rows.SequenceEqual(other.Rows);
}

/// <summary>
/// Everything the in-game overlay shows, computed fresh each tick from live state. Immutable so the
/// overlay window (and tests) can compare one snapshot to the next without racing the engine thread
/// that produces it.
/// </summary>
/// <param name="StarSystem">The system the commander is currently in, or null before the first Location/FSDJump.</param>
/// <param name="NextJumpSystem">The next waypoint on the plotted route, or null when no route is active.</param>
/// <param name="FuelMain">Main tank fuel, in tonnes.</param>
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
/// <param name="Panel">
/// A generic panel drawn instead of the Elite Dangerous lines (Star Citizen mode), or null for the usual
/// Elite content.
/// </param>
public sealed record OverlayContent(
    string? StarSystem,
    string? NextJumpSystem,
    double FuelMain,
    double FuelCapacity,
    string? BioSignalBody,
    int BioSignalCount,
    IReadOnlyList<OverlayShortfallLine> ColonisationShortfalls,
    string? BioSignalDetail = null,
    OverlayCarrierStatus? Carrier = null,
    double? CreditsPerHour = null,
    OverlayPanel? Panel = null)
{
    /// <summary>An empty snapshot — nothing known yet, shown before the engine has any state.</summary>
    public static OverlayContent Empty { get; } =
        new(null, null, 0, 0, null, 0, Array.Empty<OverlayShortfallLine>(), null, null);

    /// <summary>Fuel remaining as a 0..1 fraction of capacity. 0 when capacity is unknown.</summary>
    public double FuelPercent => FuelCapacity > 0 ? Math.Clamp(FuelMain / FuelCapacity, 0, 1) : 0;

    /// <summary>True once fuel has dropped to a quarter of the tank or below.</summary>
    public bool FuelLow => FuelCapacity > 0 && FuelPercent <= 0.25;

    /// <summary>True when the current body is known to carry at least one biological signal.</summary>
    public bool HasBioSignals => BioSignalCount > 0;

    /// <summary>True when there is an active construction site with at least one outstanding commodity.</summary>
    public bool HasColonisationShortfall => ColonisationShortfalls.Count > 0;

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
            && (Panel is null ? other.Panel is null : Panel.SameAs(other.Panel))
            && ColonisationShortfalls.SequenceEqual(other.ColonisationShortfalls);
    }
}
