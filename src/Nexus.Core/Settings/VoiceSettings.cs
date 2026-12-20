namespace Nexus.Core.Settings;

/// <summary>
/// Settings for spoken callouts (fuel low, scan complete, shopping-list item acquired). Backed by
/// the platform's TTS engine (SAPI on Windows); a no-op elsewhere regardless of this flag.
/// </summary>
public sealed class VoiceSettings
{
    /// <summary>When true, callouts are spoken through the platform's TTS engine. Default off.</summary>
    public bool Enabled { get; set; }

    /// <summary>Chosen voice name (as reported by <c>IVoice.AvailableVoices</c>), or null for the engine's default.</summary>
    public string? VoiceName { get; set; }

    /// <summary>Playback volume, 0-100.</summary>
    public int Volume { get; set; } = 100;

    /// <summary>
    /// Names of <c>VoiceCalloutKind</c> members that are turned off. Empty (the default) means every
    /// callout kind is enabled; a name present here is silenced.
    /// </summary>
    public HashSet<string> DisabledCallouts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
