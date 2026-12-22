using System.Text.Json;
using System.Text.Json.Serialization;

namespace SignalThread.Elite.Journal;

/// <summary>Shared JSON options for reading Elite Dangerous journal/status payloads.</summary>
public static class JournalJson
{
    /// <summary>Case-insensitive names, and numbers accepted as strings.</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        // ED events are PascalCase ("StarSystem") but envelope keys are lowercase
        // ("event", "timestamp"); case-insensitive covers both.
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };
}
