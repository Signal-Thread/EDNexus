using System.Text.Json;

namespace EDNexus.Core.Surface;

/// <summary>A named point on a body the commander wants to find. Treated as immutable once stored: edits replace it.</summary>
public sealed class GroundTarget : SurfacePlace
{
    /// <summary>Stable id.</summary>
    public string Id { get; set; } = "";

    /// <summary>The commander's name for it.</summary>
    public string Name { get; set; } = "";

    /// <summary>
    /// Whether this target is on the given body. Full body names carry the system's name, so a target
    /// saved without a system matches on the body alone.
    /// </summary>
    public bool IsOn(string? starSystem, string? body)
        => body is { Length: > 0 } && string.Equals(Body, body, StringComparison.OrdinalIgnoreCase)
           && (StarSystem.Length == 0 || string.IsNullOrEmpty(starSystem)
               || string.Equals(StarSystem, starSystem, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The saved ground targets (<c>ground-targets.json</c>).</summary>
public sealed class GroundTargetData
{
    /// <summary>The format this build reads and writes.</summary>
    public const int CurrentVersion = 1;

    /// <summary>File format version, for later migrations.</summary>
    public int Version { get; set; } = CurrentVersion;

    /// <summary>The target being tracked, if any.</summary>
    public string? ActiveId { get; set; }

    /// <summary>Whether the arrival cue for the tracked target has already been given.</summary>
    public bool ArrivalGiven { get; set; }

    /// <summary>Every target, on every body.</summary>
    public List<GroundTarget> Targets { get; set; } = [];
}

/// <summary>
/// Reads and writes <c>ground-targets.json</c>, atomically, never throwing. A file that cannot be used
/// (damaged, or from another version) is moved aside; while one cannot be read or moved, nothing is saved.
/// </summary>
public sealed class GroundTargetStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly object _gate = new();
    private readonly Action<string, string> _move;
    private bool _unreadable;

    /// <param name="directory">The app data folder.</param>
    public GroundTargetStore(string directory) : this(directory, File.Move) { }

    /// <summary>For tests: <paramref name="move"/> stands in for setting a bad file aside.</summary>
    internal GroundTargetStore(string directory, Action<string, string> move)
    {
        Path = System.IO.Path.Combine(directory, "ground-targets.json");
        _move = move;
    }

    /// <summary>The file's full path (it may not exist yet).</summary>
    public string Path { get; }

    /// <summary>The saved data, without entries that cannot be used; empty when there is none (an unusable file is set aside).</summary>
    public GroundTargetData Load()
    {
        lock (_gate)
        {
            _unreadable = false;
            try
            {
                if (!File.Exists(Path)) return new();
                if (JsonSerializer.Deserialize<GroundTargetData>(File.ReadAllText(Path)) is { Version: GroundTargetData.CurrentVersion } data)
                {
                    data.Targets = (data.Targets ?? [])
                        .Where(t => t is { Id.Length: > 0, Body.Length: > 0, Name: not null, StarSystem: not null }
                                    && Math.Abs(t.Latitude) <= 90 && Math.Abs(t.Longitude) <= 180)
                        .DistinctBy(t => t.Id)
                        .ToList();
                    return data;
                }
                Quarantine();
            }
            catch (JsonException)
            {
                Quarantine();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked right now. The targets are typed by hand, so never save an empty list over them.
                _unreadable = true;
            }
            return new();
        }
    }

    /// <summary>Write the data (temp file, then swap). Returns false instead of throwing.</summary>
    public bool TrySave(GroundTargetData data)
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
            catch
            {
                return false;
            }
        }
    }

    private void Quarantine()
    {
        try { _move(Path, $"{Path}.corrupt-{DateTime.UtcNow:yyyyMMddTHHmmssfff}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _unreadable = true; }
    }
}
