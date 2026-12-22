using SignalThread.Elite.Journal;
using EDNexus.Core.State;

namespace EDNexus.Core.SiteSurveys;

/// <summary>
/// Feature service behind the Site Surveys card: a record per site the commander approaches, with the
/// points they mark at their own position. Nothing is bundled. It owns its own state and only reads
/// <see cref="CommanderState"/> (for the surface position and system name).
/// </summary>
/// <remarks>
/// <para>An <c>ApproachSettlement</c> naming a Guardian site (<see cref="SiteRules.KindOf"/>) creates the
/// site's record, or reopens the one it already has, and selects it. A human settlement not surveyed before
/// becomes the <see cref="Draft"/> instead, which is kept once a point or note is recorded there.</para>
/// <para>Saves are debounced. Each one is a snapshot taken when the change was made, and a change made while
/// <c>suppressed</c> (developer mode) takes none, so fabricated sites never reach the file.</para>
/// <para>Thread-safe: bus handlers run on the watcher thread and the card on the UI thread.
/// <see cref="Changed"/> is raised outside the lock.</para>
/// </remarks>
public sealed class SiteSurveyService : IDisposable
{
    /// <summary>How many surveys may be held before an import that would add another is refused. Visits are not limited.</summary>
    public const int MaxSitesForImport = 500;

    private readonly CommanderState _state;
    private readonly SiteSurveyStore? _store;
    private readonly Func<bool> _suppressed;
    private readonly TimeProvider _time;
    private readonly TimeSpan _saveDelay;
    private readonly Timer? _saveTimer;
    private readonly object _gate = new();
    private SiteSurveyData _data = new();
    private SiteSurveyData? _pending;
    private int _version;
    private bool _saveFailed;
    private bool _disposed;

    /// <summary>Raised after anything changes. May fire on a background thread.</summary>
    public event Action? Changed;

    /// <param name="bus">The journal bus.</param>
    /// <param name="state">The live state; subscribe its tracker first so the position is current.</param>
    /// <param name="store">Where surveys are saved; null keeps them in memory only (the CLI, tests).</param>
    /// <param name="suppressed">While true, changes are not saved (developer mode).</param>
    /// <param name="time">Clock for recording stamps.</param>
    /// <param name="saveDelay">How long to wait for more changes before writing (default 1 s).</param>
    public SiteSurveyService(
        JournalEventBus bus, CommanderState state, SiteSurveyStore? store = null,
        Func<bool>? suppressed = null, TimeProvider? time = null, TimeSpan? saveDelay = null)
    {
        _state = state;
        _store = store;
        _suppressed = suppressed ?? (() => false);
        _time = time ?? TimeProvider.System;
        _saveDelay = saveDelay ?? TimeSpan.FromSeconds(1);
        if (store is not null)
        {
            _saveTimer = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
            _data = store.Load();
        }
        bus.Subscribe("ApproachSettlement", OnApproach);
    }

    /// <summary>Bumped on every change; a UI can skip work while it is unchanged.</summary>
    public int Version { get { lock (_gate) return _version; } }

    /// <summary>Every survey, oldest record first.</summary>
    public IReadOnlyList<SiteSurvey> Sites { get { lock (_gate) return _data.Sites; } }

    /// <summary>The settlement approached last, while nothing has been recorded there; not saved and not in <see cref="Sites"/>.</summary>
    public SiteSurvey? Draft { get { lock (_gate) return _data.Draft; } }

    /// <summary>
    /// The place approached last, when the game did not say whether it is a settlement or a port.
    /// <see cref="StartOffered"/> surveys it as a settlement.
    /// </summary>
    public SiteSurvey? Offer { get { lock (_gate) return _data.Offer; } }

    /// <summary>True when the last save did not reach the disk.</summary>
    public bool SaveFailed { get { lock (_gate) return _saveFailed; } }

    /// <summary>True while changes are not being saved (developer mode).</summary>
    public bool IsSuppressed => _suppressed();

    /// <summary>The survey the card shows; remembered. Setting an unknown id is ignored.</summary>
    public string? SelectedId
    {
        get { lock (_gate) return _data.SelectedId; }
        set => Mutate(d => value == d.SelectedId || (d.Draft?.Id != value && d.Sites.All(s => s.Id != value)) ? null : d with { SelectedId = value });
    }

    /// <summary>Keep a survey of the <see cref="Offer"/> and select it. False when there is none.</summary>
    public bool StartOffered() => Mutate(d => d.Offer is { } site ? d with { Sites = [.. d.Sites, site], SelectedId = site.Id, Offer = null } : null);

    /// <summary>
    /// Record a point where the commander is standing right now. Returns why not when there is no usable
    /// position. A blank name is fine: the kind identifies the point.
    /// </summary>
    public SitePositionProblem AddPoint(string siteId, SitePointKind kind, string? name = null, string? note = null)
    {
        var result = SitePositionProblem.NoPosition;
        MutateSite(siteId, site =>
        {
            var position = _state.Position;
            result = SiteRules.Check(site, position);
            if (result != SitePositionProblem.None) return site;
            var point = new SitePoint
            {
                Id = Guid.NewGuid().ToString("N"),
                Kind = kind,
                Name = SiteRules.Clean(name, SiteRules.MaxNameLength).Trim(),
                Note = SiteRules.Clean(note, SiteRules.MaxPointNoteLength).Trim(),
                Latitude = position!.Latitude,
                Longitude = position.Longitude,
                Recorded = _time.GetUtcNow(),
            };
            return site with { PlanetRadius = position.PlanetRadius ?? site.PlanetRadius, Points = [.. site.Points, point] };
        });
        return result;
    }

    /// <summary>Delete one point. False when there is no such point.</summary>
    public bool RemovePoint(string siteId, string pointId)
        => MutateSite(siteId, s => s.Points.Any(p => p.Id == pointId) ? s with { Points = s.Points.Where(p => p.Id != pointId).ToList() } : s);

    /// <summary>Put a deleted point back at its place in the list. False when it is there, or the site is gone or full.</summary>
    public bool RestorePoint(string siteId, SitePoint point, int index) => MutateSite(siteId, s =>
    {
        if (s.Points.Count >= SiteRules.MaxPoints || s.Points.Any(p => p.Id == point.Id)) return s;
        var points = s.Points.ToList();
        points.Insert(Math.Clamp(index, 0, points.Count), point);
        return s with { Points = points };
    });

    /// <summary>Replace the notes on a site.</summary>
    public bool SetNote(string siteId, string? note)
        => MutateSite(siteId, s => s with { Note = SiteRules.Clean(note, SiteRules.MaxSiteNoteLength, multiline: true) });

    /// <summary>Delete a survey and its points. False for an unknown id. The next approach starts a new one.</summary>
    public bool Remove(string siteId) => Mutate(d =>
    {
        if (d.Sites.All(s => s.Id != siteId)) return null;
        var left = d.Sites.Where(s => s.Id != siteId).ToList();
        return d with { Sites = left, SelectedId = d.SelectedId == siteId ? left.MaxBy(s => s.LastVisited)?.Id : d.SelectedId };
    });

    /// <summary>
    /// Import a shared survey file. A site not held yet is added; for one already held, only points with an
    /// unknown id are added. Existing points and notes are never changed (an empty site note takes the
    /// file's). Any problem refuses the whole file.
    /// </summary>
    public async Task<SiteImportResult> ImportAsync(Stream stream, CancellationToken ct = default)
    {
        var bytes = await SiteSurveyFile.ReadLimitedAsync(stream, ct).ConfigureAwait(false);
        if (bytes is null) return new SiteImportResult(SiteImportError.TooLarge);
        var (incoming, result) = SiteSurveyFile.Parse(bytes);
        if (incoming is null) return result;

        Mutate(d =>
        {
            // The place just approached is held already as far as merging goes, even with nothing recorded there.
            if ((d.Draft ?? d.Offer) is { } here && SiteRules.IsSameSite(here, incoming))
                d = d with { Sites = [.. d.Sites, here], Draft = null, Offer = null };
            if (d.Sites.FirstOrDefault(s => SiteRules.IsSameSite(s, incoming)) is not { } mine)
            {
                if (d.Sites.Count >= MaxSitesForImport)
                {
                    result = new SiteImportResult(SiteImportError.TooManySites);
                    return null;
                }
                var added = incoming with { Id = Guid.NewGuid().ToString("N") };
                result = new SiteImportResult(SiteImportError.None, SiteId: added.Id, Added: added.Points.Count);
                return d with { Sites = [.. d.Sites, added], SelectedId = added.Id };
            }

            // Judged against this commander's own record of where the site is, not only the file's.
            var merged = mine with { PlanetRadius = mine.PlanetRadius ?? incoming.PlanetRadius, Note = mine.Note.Length > 0 ? mine.Note : incoming.Note };
            var held = mine.Points.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            var fresh = new List<SitePoint>();
            for (var i = 0; i < incoming.Points.Count; i++)
            {
                var p = incoming.Points[i];
                if (held.Contains(p.Id)) continue;
                if (SiteRules.IsTooFar(merged, merged.PlanetRadius, p.Latitude, p.Longitude))
                {
                    result = new SiteImportResult(SiteImportError.PointTooFar, i + 1);
                    return null;
                }
                fresh.Add(p);
            }
            if (mine.Points.Count + fresh.Count > SiteRules.MaxPoints)
            {
                result = new SiteImportResult(SiteImportError.TooManyPoints);
                return null;
            }
            result = new SiteImportResult(SiteImportError.None, SiteId: mine.Id, Added: fresh.Count, Skipped: incoming.Points.Count - fresh.Count);
            merged = merged with { Points = [.. mine.Points, .. fresh] };
            return d with { Sites = d.Sites.Select(s => s.Id == mine.Id ? merged : s).ToList(), SelectedId = mine.Id };
        });
        return result;
    }

    /// <summary>Write pending changes now (a no-op without a store or without changes).</summary>
    public void Flush()
    {
        lock (_gate)
        {
            if (_pending is not { } data || _store is null) return;
            _pending = null;
            _saveFailed = !_store.TrySave(data);
            if (_saveFailed) System.Diagnostics.Trace.TraceWarning($"Site surveys: could not save {_store.Path}.");
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _saveTimer?.Dispose();
        Flush();
    }

    private void OnApproach(JournalEntry e)
    {
        var kind = SiteRules.KindOf(e);
        var seen = SiteRules.FromApproach(e, _state.StarSystem);
        Mutate(d =>
        {
            // Whatever this place is, the last one is no longer the one approached. A draft only goes away here.
            var next = d with { Draft = null, Offer = null };
            if (seen is null) return d.Draft is null && d.Offer is null ? null : next;

            // The start-up replay repeats approaches already applied last time.
            var repeated = e.IsHistorical && d.HandledThrough is { } done && e.Timestamp <= done;
            var known = d.Sites.FirstOrDefault(s => SiteRules.IsSameSite(s, seen));
            if (known is null && kind != ApproachKind.Guardian)
            {
                // Commanders pass many settlements: nothing is kept until something is recorded there. Drafts
                // are not saved, so a repeated approach brings one back, but it does not take the selection
                // from a survey the commander had open.
                var fresh = d.Draft is { } draft && SiteRules.IsSameSite(draft, seen) ? SiteRules.Reopen(draft, seen) : seen with { Id = Guid.NewGuid().ToString("N") };
                if (kind == ApproachKind.Unclear) return next with { Offer = fresh };
                var select = !repeated || d.Sites.All(s => s.Id != d.SelectedId);
                return next with { Draft = fresh, SelectedId = select ? fresh.Id : d.SelectedId, HandledThrough = Through(d, e) };
            }
            if (repeated) return d.Draft is null && d.Offer is null ? null : next;

            if (known is null)
            {
                var added = seen with { Id = Guid.NewGuid().ToString("N") };
                return next with { Sites = [.. d.Sites, added], SelectedId = added.Id, HandledThrough = Through(d, e) };
            }
            var reopened = SiteRules.Reopen(known, seen);
            return next with { Sites = d.Sites.Select(s => s.Id == known.Id ? reopened : s).ToList(), SelectedId = known.Id, HandledThrough = Through(d, e) };
        });
    }

    private static DateTimeOffset Through(SiteSurveyData d, JournalEntry e) => d.HandledThrough is { } t && t > e.Timestamp ? t : e.Timestamp;

    /// <summary>Change one survey. A draft that changes is kept from then on.</summary>
    private bool MutateSite(string siteId, Func<SiteSurvey, SiteSurvey> change) => Mutate(d =>
    {
        if (d.Draft is { } draft && draft.Id == siteId)
        {
            var kept = change(draft);
            return kept == draft ? null : d with { Sites = [.. d.Sites, kept], Draft = null };
        }
        if (d.Sites.FirstOrDefault(s => s.Id == siteId) is not { } site) return null;
        var changed = change(site);
        return ReferenceEquals(changed, site) || changed == site ? null : d with { Sites = d.Sites.Select(s => s.Id == siteId ? changed : s).ToList() };
    });

    /// <summary>Swap in the changed data, schedule the save and announce it. A null result means "no change".</summary>
    private bool Mutate(Func<SiteSurveyData, SiteSurveyData?> change)
    {
        lock (_gate)
        {
            if (change(_data) is not { } next) return false;
            _data = next;
            _version++;
            if (_store is not null && !_disposed && !_suppressed())
            {
                _pending = next;
                _saveTimer?.Change(_saveDelay, Timeout.InfiniteTimeSpan);
            }
        }
        Changed?.Invoke();
        return true;
    }
}
