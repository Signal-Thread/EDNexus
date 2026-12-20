namespace Nexus.Core.Voice;

/// <summary>
/// Platform abstraction for text-to-speech. Implementations that can't speak at all (an unsupported
/// OS, or no TTS engine installed) report <see cref="IsAvailable"/> as false and treat every other
/// call as a no-op — see <see cref="NullVoice"/>.
/// </summary>
public interface IVoice
{
    /// <summary>Whether this platform has a working TTS engine behind it.</summary>
    bool IsAvailable { get; }

    /// <summary>Installed voice names, if the engine can enumerate them. Empty when unknown/unavailable.</summary>
    IReadOnlyList<string> AvailableVoices { get; }

    /// <summary>The voice currently selected, or null for the engine's default.</summary>
    string? SelectedVoice { get; }

    /// <summary>Select a voice by name (from <see cref="AvailableVoices"/>), or null for the default.</summary>
    void SetVoice(string? name);

    /// <summary>Set playback volume, 0-100.</summary>
    void SetVolume(int percent);

    /// <summary>Speak the given text. Returns immediately; playback is asynchronous. A no-op when unavailable.</summary>
    void Speak(string text);
}
