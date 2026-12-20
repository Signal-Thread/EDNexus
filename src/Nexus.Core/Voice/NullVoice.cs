namespace Nexus.Core.Voice;

/// <summary>
/// No-op <see cref="IVoice"/> for platforms without a native TTS implementation (Linux, macOS) and
/// for the CLI harness, which has nothing to speak through.
/// </summary>
public sealed class NullVoice : IVoice
{
    public bool IsAvailable => false;
    public IReadOnlyList<string> AvailableVoices { get; } = Array.Empty<string>();
    public string? SelectedVoice => null;
    public void SetVoice(string? name) { }
    public void SetVolume(int percent) { }
    public void Speak(string text) { }
}
