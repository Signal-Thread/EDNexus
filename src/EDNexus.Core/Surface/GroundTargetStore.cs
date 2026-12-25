using System.Text.Json;
using Nexus.Core.Settings;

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
    private readonly JsonDataFile<GroundTargetData> _file;

    /// <param name="directory">The app data folder.</param>
    public GroundTargetStore(string directory) : this(directory, File.Move) { }

    /// <summary>For tests: <paramref name="move"/> stands in for setting a bad file aside.</summary>
    internal GroundTargetStore(string directory, Action<string, string> move)
        => _file = new(System.IO.Path.Combine(directory, "ground-targets.json"), "Ground targets", Options, Repair, move);

    /// <summary>The file's full path (it may not exist yet).</summary>
    public string Path => _file.Path;

    /// <summary>The saved data; empty when there is none or it cannot be used (an unusable file is set aside).</summary>
    public GroundTargetData Load() => _file.Load();

    /// <summary>Writes the data atomically. Returns false instead of throwing.</summary>
    public bool TrySave(GroundTargetData data) => _file.TrySave(data);

    /// <summary>Drops entries that cannot be used; null for a document of another version.</summary>
    private static GroundTargetData? Repair(GroundTargetData data)
    {
        if (data.Version != GroundTargetData.CurrentVersion) return null;
        data.Targets = (data.Targets ?? [])
            .Where(t => t is { Id.Length: > 0, Body.Length: > 0, Name: not null, StarSystem: not null }
                        && Math.Abs(t.Latitude) <= 90 && Math.Abs(t.Longitude) <= 180)
            .DistinctBy(t => t.Id)
            .ToList();
        return data;
    }
}
