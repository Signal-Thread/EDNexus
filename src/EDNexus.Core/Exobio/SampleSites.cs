using System.Text.Json;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;
using EDNexus.Core.Surface;

namespace EDNexus.Core.Exobio;

/// <summary>Where one organic sample was taken.</summary>
/// <param name="SystemAddress">The system, from the sampler event.</param>
/// <param name="BodyId">The body within it, from the sampler event.</param>
/// <param name="BodyName">The body's name, for matching against the live surface position.</param>
/// <param name="SpeciesKey">The species the sample belongs to (<see cref="OrganicScan.SpeciesKey"/>).</param>
/// <param name="Stage">1 for the Log, 2 for the Sample, 3 for the Analyse.</param>
/// <param name="Latitude">Degrees, where the commander stood.</param>
/// <param name="Longitude">Degrees, where the commander stood.</param>
/// <param name="Taken">When the sample was taken (journal time).</param>
public sealed record SampleSite(
    long SystemAddress,
    int BodyId,
    string BodyName,
    string SpeciesKey,
    int Stage,
    double Latitude,
    double Longitude,
    DateTimeOffset Taken)
{
    /// <summary>The body this sample is on.</summary>
    public BodyKey Body => new(SystemAddress, BodyId);
}

/// <summary>The saved sample positions (<c>exobio-samples.json</c>).</summary>
public sealed class SampleSiteData
{
    /// <summary>File format version, for later migrations.</summary>
    public int Version { get; set; } = 1;

    /// <summary>Every recorded sample position not yet discarded.</summary>
    public List<SampleSite> Sites { get; set; } = [];
}

/// <summary>Reads and writes <c>exobio-samples.json</c>, atomically, never throwing.</summary>
public sealed class SampleSiteStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly object _gate = new();

    /// <param name="directory">The app data folder.</param>
    public SampleSiteStore(string directory) => Path = System.IO.Path.Combine(directory, "exobio-samples.json");

    /// <summary>The file's full path (it may not exist yet).</summary>
    public string Path { get; }

    /// <summary>The saved data; empty when there is none or it cannot be read (a corrupt file is set aside).</summary>
    public SampleSiteData Load()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(Path)) return new();
                if (JsonSerializer.Deserialize<SampleSiteData>(File.ReadAllText(Path)) is { } data)
                {
                    data.Sites ??= [];
                    data.Sites.RemoveAll(s => s is null || s.SpeciesKey is null || s.BodyName is null);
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
                // Locked right now: start empty; nothing is lost but the rings until the next sample.
            }
            return new();
        }
    }

    /// <summary>Write the data (temp file, then swap). Returns false instead of throwing.</summary>
    public bool TrySave(SampleSiteData data)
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

    private void Quarantine()
    {
        try { File.Move(Path, $"{Path}.corrupt-{DateTime.UtcNow:yyyyMMddTHHmmssfff}"); }
        catch { }
    }
}

/// <summary>
/// Records where each organic sample was taken, so the sampling guide can say how far the commander is
/// from earlier samples of the same species. Owns its own state; reads <see cref="CommanderState.Position"/>
/// (which <see cref="StateTracker"/> keeps from <c>Status.json</c>) but never writes it.
/// </summary>
/// <remarks>
/// <para>Recording rules:</para>
/// <list type="bullet">
/// <item>A position is recorded only for a live sampler event (not history replayed at startup, when the
/// position on hand is today's, not the one at the time) and only when the live position is on the body the
/// event names.</item>
/// <item>The <c>Analyse</c> (third sample) completes the species: its positions are discarded.</item>
/// <item>Death discards every position, as it does the samples themselves.</item>
/// <item>Positions are kept per body and species, so leaving the body and coming back keeps them; they are
/// shown only while the commander is back on that body. Positions older than <see cref="MaxAge"/> are
/// dropped on load.</item>
/// </list>
/// </remarks>
public sealed class SampleSiteTracker
{
    /// <summary>How long an unfinished species' positions are kept between sessions.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(14);

    private readonly CommanderState _state;
    private readonly SampleSiteStore? _store;
    private readonly Func<bool>? _saveSuppressed;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private readonly List<SampleSite> _sites = [];

    /// <summary>Raised after a position is recorded or discarded.</summary>
    public event Action? Changed;

    /// <param name="bus">The journal bus.</param>
    /// <param name="state">The live state, for the surface position.</param>
    /// <param name="store">Where positions persist between sessions; null (the CLI) keeps them in memory only.</param>
    /// <param name="saveSuppressed">True while nothing may be written (developer mode's fabricated events).</param>
    /// <param name="time">The clock used to age out old positions on load.</param>
    public SampleSiteTracker(
        JournalEventBus bus,
        CommanderState state,
        SampleSiteStore? store = null,
        Func<bool>? saveSuppressed = null,
        TimeProvider? time = null)
    {
        _state = state;
        _store = store;
        _saveSuppressed = saveSuppressed;
        _time = time ?? TimeProvider.System;

        if (store is not null)
        {
            var cutoff = _time.GetUtcNow() - MaxAge;
            _sites.AddRange(store.Load().Sites.Where(s => s.Taken >= cutoff));
        }

        bus.Subscribe("ScanOrganic", OnScanOrganic);
        bus.Subscribe("Died", OnDied);
    }

    /// <summary>Every recorded position, oldest first.</summary>
    public IReadOnlyList<SampleSite> Sites
    {
        get { lock (_gate) return _sites.ToList(); }
    }

    /// <summary>The recorded positions for one species on one body, oldest first.</summary>
    public IReadOnlyList<SampleSite> SitesFor(BodyKey body, string speciesKey)
    {
        lock (_gate)
            return _sites.Where(s => s.Body == body && string.Equals(s.SpeciesKey, speciesKey, StringComparison.Ordinal)).ToList();
    }

    /// <summary>
    /// The sampling guide for the run in progress, measured from the live position. Null when there is no
    /// run in progress, or the commander is not on its body.
    /// </summary>
    public SamplingGuide? Guide(OrganicScan? active, SurfacePosition? position)
    {
        if (active is not { Complete: false } || active.SpeciesKey.Length == 0) return null;
        return SamplingGuide.For(active, SitesFor(active.Key, active.SpeciesKey), position);
    }

    private void OnScanOrganic(JournalEntry e)
    {
        if (e.GetInt64("SystemAddress") is not long system || e.GetInt64("Body") is not long body) return;
        var speciesKey = e.GetString("Species") ?? e.GetLocalised("Species");
        if (speciesKey is null) return;

        var stage = e.GetString("ScanType")?.ToLowerInvariant() switch
        {
            "sample" => 2,
            "analyse" or "analyze" => 3,
            _ => 1,
        };

        bool changed;
        lock (_gate)
        {
            if (stage == 3)
            {
                // The species is complete: nothing left to keep clear of. Only positions taken before it, so a
                // replayed Analyse of an earlier run never wipes a later run of the same species.
                changed = _sites.RemoveAll(s => s.SystemAddress == system && s.BodyId == (int)body && s.Taken <= e.Timestamp
                                                && string.Equals(s.SpeciesKey, speciesKey, StringComparison.Ordinal)) > 0;
            }
            else if (e.IsHistorical)
            {
                // History replayed at startup: the positions on hand are today's, not the ones at the time,
                // and a replayed Log must not wipe the positions saved for that same run last session.
                changed = false;
            }
            else
            {
                changed = false;
                if (stage == 1)
                {
                    // A new Log restarts the species on this body: earlier positions of an abandoned run go.
                    changed = _sites.RemoveAll(s => s.SystemAddress == system && s.BodyId == (int)body
                                                    && string.Equals(s.SpeciesKey, speciesKey, StringComparison.Ordinal)) > 0;
                }

                changed |= TryRecord(e, system, (int)body, speciesKey, stage);
            }
        }

        if (changed) Save();
        if (changed) Changed?.Invoke();
    }

    /// <summary>Record the live position, when it is on the body the event names. Called under the lock.</summary>
    private bool TryRecord(JournalEntry e, long system, int body, string speciesKey, int stage)
    {
        if (_state.Position is not { } pos) return false;

        // The sampler names the body by id only. The position names it by name; check it against the
        // body the state says the commander is on, so a stale fix from another body is never used.
        var bodyName = pos.BodyName ?? _state.Body;
        if (bodyName is null) return false;
        if (_state.Body is { Length: > 0 } stateBody && pos.BodyName is { Length: > 0 } posBody
            && !string.Equals(stateBody, posBody, StringComparison.OrdinalIgnoreCase))
            return false;

        // A repeated stage (a resumed run) replaces the earlier position for that stage.
        _sites.RemoveAll(s => s.SystemAddress == system && s.BodyId == body && s.Stage == stage
                              && string.Equals(s.SpeciesKey, speciesKey, StringComparison.Ordinal));
        _sites.Add(new SampleSite(system, body, bodyName, speciesKey, stage, pos.Latitude, pos.Longitude, e.Timestamp));
        return true;
    }

    private void OnDied(JournalEntry e)
    {
        bool changed;
        lock (_gate)
        {
            // Samples taken before the death are forfeit. Bounded by time so a replayed death from earlier
            // in the journal never wipes positions recorded after it.
            changed = _sites.RemoveAll(s => s.Taken <= e.Timestamp) > 0;
        }

        if (!changed) return;
        Save();
        Changed?.Invoke();
    }

    private void Save()
    {
        if (_store is null || _saveSuppressed?.Invoke() == true) return;
        SampleSiteData data;
        lock (_gate) data = new SampleSiteData { Sites = _sites.ToList() };
        _store.TrySave(data);
    }
}
