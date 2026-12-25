namespace Nexus.Core.Overlay;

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
/// A generic panel of rows for an in-game overlay: a heading and rows of text or gauges. Each app builds
/// it from its own game's picture; the shared overlay window (Nexus.UI) draws it.
/// </summary>
/// <param name="Title">The panel's heading.</param>
/// <param name="Rows">The rows, top to bottom.</param>
public sealed record OverlayPanel(string Title, IReadOnlyList<OverlayPanelRow> Rows)
{
    /// <summary>
    /// What is worth a glance right now, as short keys (see <see cref="OverlayPresence"/>): a key that was not
    /// there before brings a temporary panel up. Not drawn, so <see cref="SameAs"/> ignores it.
    /// </summary>
    public IReadOnlyList<string> Cues { get; init; } = [];

    /// <summary>Whether a transient alert line is showing. It has its own lifetime, so the panel stays up with it.</summary>
    public bool HasAlert => Rows.Any(r => r.Emphasis == OverlayEmphasis.Alert);

    /// <summary>Whether <paramref name="other"/> would draw exactly the same, rows compared by value.</summary>
    public bool SameAs(OverlayPanel? other)
        => other is not null && Title == other.Title && Rows.SequenceEqual(other.Rows);
}
