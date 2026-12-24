using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Nexus.Core.Settings;

namespace EDNexus.Core.Settings;

/// <summary>One <see cref="JsonDataFile{T}"/> per commander, named <c>&lt;prefix&gt;.&lt;commander&gt;.json</c>.</summary>
/// <typeparam name="T">The document.</typeparam>
internal sealed class CommanderDataFiles<T>(string directory, string prefix, string what) where T : class, new()
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly ConcurrentDictionary<string, JsonDataFile<T>> _files = new(StringComparer.Ordinal);

    /// <summary>Where <paramref name="commander"/>'s file lives (it may not exist yet).</summary>
    public string PathFor(string commander)
    {
        var sb = new StringBuilder();
        var invalid = Path.GetInvalidFileNameChars();
        foreach (var ch in commander.Trim().ToLowerInvariant())
            sb.Append(Array.IndexOf(invalid, ch) >= 0 || char.IsWhiteSpace(ch) ? '_' : ch);
        return Path.Combine(directory, $"{prefix}.{sb}.json");
    }

    /// <summary>What is saved for <paramref name="commander"/>; empty when nothing is or it is unreadable.</summary>
    public T Load(string commander) => string.IsNullOrWhiteSpace(commander) ? new() : FileFor(commander).Load();

    /// <summary>Writes the data atomically. Returns false instead of throwing.</summary>
    public bool TrySave(string commander, T data) => !string.IsNullOrWhiteSpace(commander) && FileFor(commander).TrySave(data);

    private JsonDataFile<T> FileFor(string commander)
        => _files.GetOrAdd(PathFor(commander), path => new JsonDataFile<T>(path, what, Options));
}
