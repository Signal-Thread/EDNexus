namespace EDNexus.Core.Modes;

/// <summary>The commander's activity-mode choices, persisted in <c>settings.json</c>.</summary>
public sealed class ModeSettings
{
    /// <summary>Master switch. Off by default: turning it on adds the mode pages.</summary>
    public bool Enabled { get; set; }

    /// <summary>Switch pages automatically during play (only while <see cref="Enabled"/>).</summary>
    public bool AutoSwitch { get; set; } = true;

    /// <summary>Ids of modes the commander turned off individually.</summary>
    public List<string> DisabledModes { get; set; } = new();

    /// <summary>Quiet time after a mode's last signal before the app switches back. Not in the UI yet.</summary>
    public int ReturnDelaySeconds { get; set; } = 60;

    /// <summary>Whether <paramref name="modeId"/> is not individually turned off.</summary>
    public bool IsModeOn(string modeId)
        => !DisabledModes.Any(d => string.Equals(d, modeId, StringComparison.OrdinalIgnoreCase));
}
