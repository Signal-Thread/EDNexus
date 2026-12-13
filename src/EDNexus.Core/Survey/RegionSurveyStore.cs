using System.Text.Json;
using System.Text.Json.Serialization;

namespace EDNexus.Core.Survey;

/// <summary>Everything remembered about the commander's region surveys (the on-disk form).</summary>
public sealed class RegionSurveyData
{
    /// <summary>File format version.</summary>
    public int Version { get; set; } = 1;

    /// <summary>The survey the card was last showing, if any.</summary>
    public string? SelectedId { get; set; }

    /// <summary>The surveys; bad entries are skipped on load.</summary>
    public List<RegionSurveyRecord?>? Surveys { get; set; }
}

/// <summary>
/// One persisted survey. Deliberately tolerant: any field may be missing or hand-edited, and the
/// service repairs or drops what it cannot use instead of throwing.
/// </summary>
public sealed class RegionSurveyRecord
{
    /// <summary>Stable id.</summary>
    public string? Id { get; set; }

    /// <summary>The commander's own name for it.</summary>
    public string? Label { get; set; }

    /// <summary>Sphere or boxel.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<SurveyRegionKind>))]
    public SurveyRegionKind Kind { get; set; }

    /// <summary>The sphere's centre system, or the boxel identifier.</summary>
    public string? Centre { get; set; }

    /// <summary>The sphere's radius in light years.</summary>
    public double RadiusLy { get; set; }

    /// <summary>What finishes a system.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<SurveyGoal>))]
    public SurveyGoal Goal { get; set; }

    /// <summary>When it was created.</summary>
    public DateTimeOffset Created { get; set; }

    /// <summary>Where the systems came from.</summary>
    public string? Source { get; set; }

    /// <summary>True when the region held more systems than were listed.</summary>
    public bool Truncated { get; set; }

    /// <summary>The region centre's galactic X, when known.</summary>
    public double? CentreX { get; set; }

    /// <summary>The region centre's galactic Y, when known.</summary>
    public double? CentreY { get; set; }

    /// <summary>The region centre's galactic Z, when known.</summary>
    public double? CentreZ { get; set; }

    /// <summary>The systems and their progress.</summary>
    public List<RegionSurveySystemRecord?>? Systems { get; set; }
}

/// <summary>One persisted system of a survey. Short property names keep large surveys small on disk.</summary>
public sealed class RegionSurveySystemRecord
{
    /// <summary>SystemAddress.</summary>
    [JsonPropertyName("a")] public long Address { get; set; }

    /// <summary>Name.</summary>
    [JsonPropertyName("n")] public string? Name { get; set; }

    /// <summary>Galactic X.</summary>
    [JsonPropertyName("x")] public double X { get; set; }

    /// <summary>Galactic Y.</summary>
    [JsonPropertyName("y")] public double Y { get; set; }

    /// <summary>Galactic Z.</summary>
    [JsonPropertyName("z")] public double Z { get; set; }

    /// <summary>Bodies per the source, when known.</summary>
    [JsonPropertyName("b")] public int? BodyCount { get; set; }

    /// <summary>When first visited.</summary>
    [JsonPropertyName("v")] public DateTimeOffset? Visited { get; set; }

    /// <summary>When fully scanned.</summary>
    [JsonPropertyName("s")] public DateTimeOffset? Scanned { get; set; }
}

/// <summary>
/// Loads and saves <see cref="RegionSurveyData"/> as one JSON file (the app keeps it beside
/// <c>settings.json</c>). Never throws: a missing or unreadable file reads as empty, and one that cannot
/// be parsed is moved aside rather than overwritten.
/// </summary>
public sealed class RegionSurveyStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly object _gate = new();

    /// <param name="directory">The folder the file lives in.</param>
    public RegionSurveyStore(string directory) => Path = System.IO.Path.Combine(directory, "surveys.json");

    /// <summary>The file's full path (it may not exist yet).</summary>
    public string Path { get; }

    /// <summary>The saved surveys; empty when none or unreadable.</summary>
    public RegionSurveyData Load()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(Path)) return new();
                var parsed = JsonSerializer.Deserialize<RegionSurveyData>(File.ReadAllText(Path), Options);
                if (parsed is not null) return parsed;
                Quarantine(Path);
            }
            catch (JsonException)
            {
                Quarantine(Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked right now; leave it alone and start empty for this session.
            }
            return new();
        }
    }

    /// <summary>Writes the data atomically (temp file, then swap). Returns false instead of throwing.</summary>
    public bool TrySave(RegionSurveyData data)
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                var tmp = Path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(data, Options));
                File.Move(tmp, Path, overwrite: true);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    private static void Quarantine(string path)
    {
        try { File.Move(path, $"{path}.corrupt-{DateTime.UtcNow:yyyyMMddTHHmmssfff}"); }
        catch { }
    }
}
