namespace EDNexus.Core.Radio;

/// <summary>
/// UI-ready text and flags for one <see cref="RadioPlayerSnapshot"/>, shared by the title-bar
/// transport and the Space Radio dashboard card so both describe the player identically. Pure — no
/// UI types — so it is unit-testable from the Core test project.
/// </summary>
/// <param name="StatusLabel">Short upper-case status badge: LIVE, BUFFERING, PAUSED, OFFLINE, STOPPED, or OFF.</param>
/// <param name="StatusDetail">One line under the badge: the station blurb, the error, or a hint.</param>
/// <param name="PlayPauseGlyph">What clicking play/pause will do (see <see cref="RadioPlayerService.ToggleActionFor"/>).</param>
/// <param name="PlayPauseTooltip">Tooltip for the play/pause control, including what a click does.</param>
/// <param name="IsLive">Audio is playing — drives the blinking LIVE dot.</param>
/// <param name="IsBuffering">The stream is connecting or refilling its buffer.</param>
/// <param name="IsError">The stream failed; <see cref="StatusDetail"/> carries the reason.</param>
/// <param name="MuteGlyph">Speaker icon reflecting mute and volume level.</param>
/// <param name="MuteTooltip">Tooltip for the mute button, naming what a click does.</param>
/// <param name="NowPlaying">
/// The current song/artist to show, or null when there is none worth showing (nothing playing or
/// paused, the station sent no title, or it only repeats the station name).
/// </param>
public sealed record RadioDisplay(
    string StatusLabel,
    string StatusDetail,
    string PlayPauseGlyph,
    string PlayPauseTooltip,
    bool IsLive,
    bool IsBuffering,
    bool IsError,
    string MuteGlyph,
    string MuteTooltip,
    string? NowPlaying)
{
    /// <summary>Glyph for <see cref="RadioToggleAction.Play"/>.</summary>
    public const string PlayGlyph = "▶";

    /// <summary>Glyph for <see cref="RadioToggleAction.Pause"/>.</summary>
    public const string PauseGlyph = "⏸";

    /// <summary>Glyph for <see cref="RadioToggleAction.Stop"/>.</summary>
    public const string StopGlyph = "⏹";

    /// <summary>Speaker glyph when muted or at zero volume.</summary>
    public const string MutedGlyph = "🔇";

    /// <summary>Speaker glyph below half volume.</summary>
    public const string QuietGlyph = "🔉";

    /// <summary>Speaker glyph at half volume and above.</summary>
    public const string LoudGlyph = "🔊";

    /// <summary>
    /// Tooltip for the developer-mode SIM marker. Entering developer mode suspends the real radio
    /// (<see cref="RadioPlayerService.SuspendForDeveloperModeAsync"/>), so nothing real is audible.
    /// </summary>
    public const string SimulationTooltip =
        "Developer mode: the radio controls drive a simulation. No audio plays and nothing is saved; "
        + "a station that was playing resumes when you leave developer mode.";

    /// <summary>Describe <paramref name="s"/> for display.</summary>
    public static RadioDisplay From(RadioPlayerSnapshot s)
    {
        var name = s.Station?.Name;
        var nowPlaying = s.Status is RadioPlaybackStatus.Playing or RadioPlaybackStatus.Paused
            ? CleanNowPlaying(s.NowPlaying, name)
            : null;

        var glyph = RadioPlayerService.ToggleActionFor(s.Status) switch
        {
            RadioToggleAction.Pause => PauseGlyph,
            RadioToggleAction.Stop => StopGlyph,
            _ => PlayGlyph,
        };

        var tooltip = s.Status switch
        {
            RadioPlaybackStatus.Error => $"{s.LastError ?? "Radio error"} — click to stop",
            RadioPlaybackStatus.Buffering => $"Buffering {name}… — click to stop",
            RadioPlaybackStatus.Playing => nowPlaying is null ? $"Playing {name}" : $"Playing {name}: {nowPlaying}",
            RadioPlaybackStatus.Paused => nowPlaying is null ? $"Paused — {name}" : $"Paused — {name}: {nowPlaying}",
            _ => name is null ? "Play the radio" : $"Play {name}",
        };

        var label = s.Status switch
        {
            RadioPlaybackStatus.Playing => "LIVE",
            RadioPlaybackStatus.Buffering => "BUFFERING",
            RadioPlaybackStatus.Paused => "PAUSED",
            RadioPlaybackStatus.Error => "OFFLINE",
            _ => s.Enabled ? "STOPPED" : "OFF",
        };

        var detail = s.Status switch
        {
            RadioPlaybackStatus.Error => string.IsNullOrWhiteSpace(s.LastError) ? "The stream could not be played." : s.LastError!,
            RadioPlaybackStatus.Buffering => name is null ? "Connecting…" : $"Connecting to {name}…",
            RadioPlaybackStatus.Paused => name is null ? "Paused." : $"Paused — press play to resume {name}.",
            _ => s.Station?.Description ?? "Pick a station and press play.",
        };

        var silent = s.Muted || s.Volume <= 0;
        var muteGlyph = silent ? MutedGlyph : s.Volume < 50 ? QuietGlyph : LoudGlyph;

        return new RadioDisplay(
            label,
            detail,
            glyph,
            tooltip,
            IsLive: s.Status == RadioPlaybackStatus.Playing,
            IsBuffering: s.Status == RadioPlaybackStatus.Buffering,
            IsError: s.Status == RadioPlaybackStatus.Error,
            muteGlyph,
            s.Muted ? "Unmute" : "Mute",
            nowPlaying);
    }

    /// <summary>
    /// Tidy a stream title for display: trimmed with runs of whitespace collapsed, or null when it is
    /// empty, only punctuation (some stations send " - " between songs), or just the station name.
    /// </summary>
    public static string? CleanNowPlaying(string? raw, string? stationName = null)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var text = string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (!text.Any(char.IsLetterOrDigit)) return null;
        if (stationName is not null && string.Equals(text, stationName, StringComparison.OrdinalIgnoreCase)) return null;
        return text;
    }
}
