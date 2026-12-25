using System.Text.Json;
using System.Text.Json.Serialization;
using Nexus.Core.Settings;

namespace EDNexus.Core.SiteSurveys;

/// <summary>
/// Loads and saves <see cref="SiteSurveyData"/> as <c>site-surveys.json</c> (the app keeps it beside
/// <c>settings.json</c>). Never throws. The points cannot be recovered from the journal, so a file that
/// cannot be used is never overwritten: a damaged one is moved aside, and while one cannot be read or moved
/// nothing is saved.
/// </summary>
public sealed class SiteSurveyStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly JsonDataFile<SiteSurveyData> _file;

    /// <param name="directory">The app data folder.</param>
    public SiteSurveyStore(string directory)
        => _file = new(System.IO.Path.Combine(directory, "site-surveys.json"), "Site surveys", Options, Repair);

    /// <summary>The file's full path (it may not exist yet).</summary>
    public string Path => _file.Path;

    /// <summary>The saved data; empty when there is none or it cannot be used (an unusable file is set aside).</summary>
    public SiteSurveyData Load() => _file.Load();

    /// <summary>Writes the data atomically. Returns false instead of throwing.</summary>
    public bool TrySave(SiteSurveyData data) => _file.TrySave(data);

    /// <summary>Drops unusable records; null for a document of another version.</summary>
    private static SiteSurveyData? Repair(SiteSurveyData data)
    {
        if (data.Version != SiteSurveyData.CurrentVersion) return null;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var sites = (data.Sites ?? []).Select(SiteRules.Repair).OfType<SiteSurvey>().Where(s => ids.Add(s.Id)).ToList();
        return data with { Sites = sites };
    }
}
