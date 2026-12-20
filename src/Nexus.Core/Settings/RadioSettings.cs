namespace Nexus.Core.Settings;

/// <summary>
/// Persisted state for the background radio player: whether it's turned on, which station was
/// last tuned, and the volume/mute levels to restore on the next launch.
/// </summary>
public sealed class RadioSettings
{
    /// <summary>Whether the radio feature is turned on. Default off so a fresh install stays silent.</summary>
    public bool RadioEnabled { get; set; } = false;

    /// <summary>Id (see <see cref="Nexus.Core.Radio.RadioStation"/>) of the last station tuned, or null if none yet.</summary>
    public string? RadioLastStation { get; set; }

    /// <summary>Output volume, 0-100.</summary>
    public int RadioVolume { get; set; } = 50;

    /// <summary>Whether output is muted.</summary>
    public bool RadioMute { get; set; } = false;

    /// <summary>
    /// Whether the radio was playing (the user last pressed play, not pause/stop) when the app
    /// closed. Only when this is set does the next launch resume <see cref="RadioLastStation"/>.
    /// Default off, so a fresh install, or settings saved before this existed, start silent.
    /// </summary>
    public bool RadioWasPlaying { get; set; } = false;
}
