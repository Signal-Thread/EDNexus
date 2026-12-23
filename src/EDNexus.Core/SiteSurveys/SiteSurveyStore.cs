using System.Text.Json;
using System.Text.Json.Serialization;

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

    private readonly object _gate = new();
    private bool _unreadable;

    /// <param name="directory">The folder the file lives in.</param>
    public SiteSurveyStore(string directory) => Path = System.IO.Path.Combine(directory, "site-surveys.json");

    /// <summary>The file's full path (it may not exist yet).</summary>
    public string Path { get; }

    /// <summary>The saved surveys, with unusable records dropped; empty when none or unreadable.</summary>
    public SiteSurveyData Load()
    {
        lock (_gate)
        {
            _unreadable = false;
            try
            {
                if (!File.Exists(Path)) return new();
                if (JsonSerializer.Deserialize<SiteSurveyData>(File.ReadAllText(Path), Options) is { Version: SiteSurveyData.CurrentVersion } data)
                {
                    var ids = new HashSet<string>(StringComparer.Ordinal);
                    var sites = (data.Sites ?? []).Select(SiteRules.Repair).OfType<SiteSurvey>().Where(s => ids.Add(s.Id)).ToList();
                    return data with { Sites = sites };
                }
                Quarantine();
            }
            catch (JsonException)
            {
                Quarantine();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _unreadable = true;
            }
            return new();
        }
    }

    /// <summary>Writes the data atomically (temp file, then swap). Returns false instead of throwing.</summary>
    public bool TrySave(SiteSurveyData data)
    {
        lock (_gate)
        {
            if (_unreadable) return false;
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                var tmp = Path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(data, Options));
                File.Move(tmp, Path, overwrite: true);
                return true;
            }
            catch (Exception)   // runs on a timer thread, where anything uncaught would end the app
            {
                return false;
            }
        }
    }

    private void Quarantine()
    {
        try { File.Move(Path, $"{Path}.corrupt-{DateTime.UtcNow:yyyyMMddTHHmmssfff}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _unreadable = true; }
    }
}
