using System.Text.Json;
using System.Text.Json.Serialization;
using Nexus.Core.Settings;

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

    private readonly JsonDataFile<RegionSurveyData> _file;

    /// <param name="directory">The app data folder.</param>
    public RegionSurveyStore(string directory)
        => _file = new(System.IO.Path.Combine(directory, "surveys.json"), "Region surveys", Options);

    /// <summary>The file's full path (it may not exist yet).</summary>
    public string Path => _file.Path;

    /// <summary>The saved data; empty when there is none or it cannot be used (an unusable file is set aside).</summary>
    public RegionSurveyData Load() => _file.Load();

    /// <summary>Writes the data atomically. Returns false instead of throwing.</summary>
    public bool TrySave(RegionSurveyData data) => _file.TrySave(data);
}
