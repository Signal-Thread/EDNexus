using SignalThread.Elite.Journal;
using EDNexus.Core.State;

namespace EDNexus.Core.Surface;

/// <summary>Where a target is from the commander, who is on its body.</summary>
/// <param name="Target">The target.</param>
/// <param name="Bearing">True bearing to it, degrees [0, 360).</param>
/// <param name="DistanceMeters">Great-circle distance in metres, or null when the planet radius is unknown.</param>
/// <param name="RelativeBearing">Bearing relative to the heading, (-180, 180], positive to the right; null when the heading is unknown.</param>
public sealed record GroundTargetFix(GroundTarget Target, double Bearing, double? DistanceMeters, double? RelativeBearing);

/// <summary>
/// The commander's ground targets: named coordinates per body, one of them tracked at a time, and the
/// moment the tracked one is reached. Owns its own state; reads <see cref="CommanderState"/> (which
/// <see cref="StateTracker"/> keeps from <c>Status.json</c>, in a ship, an SRV or on foot alike) but never
/// writes it. Safe to call from the UI thread while the journal thread publishes.
/// </summary>
/// <remarks>
/// <see cref="Arrived"/> is raised once, on the first live position within the arrival radius. It can be
/// raised again only after the commander has gone beyond <see cref="RearmFactor"/> times the radius (so
/// wandering about the edge stays quiet), been on another body, or picked the target again. Losing the position
/// altogether (boarding, a menu) does not count as leaving, nor does restarting the app. Distance is
/// along the surface, so altitude is not part of it.
/// </remarks>
public sealed class GroundTargetTracker
{
    /// <summary>How far out, in arrival radii, the commander must go before the cue can be given again.</summary>
    public const double RearmFactor = 1.5;

    /// <summary>Longest name kept.</summary>
    public const int MaxNameLength = 40;

    private readonly CommanderState _state;
    private readonly GroundTargetStore? _store;
    private readonly Func<bool>? _saveSuppressed;
    private readonly Func<double> _arrivalRadius;
    private readonly object _gate = new();
    private readonly List<GroundTarget> _targets = [];
    private string? _activeId;
    private bool _arrivalGiven;
    private Removed? _removed;
    private int _version;

    /// <summary>Raised when the tracked target is reached. See the remarks for when it can repeat.</summary>
    public event Action<GroundTarget>? Arrived;

    /// <param name="bus">The journal bus. Construct this after the <see cref="StateTracker"/>, so the position is current.</param>
    /// <param name="state">The live state, for the surface position.</param>
    /// <param name="store">Where targets persist between sessions; null (the CLI) keeps them in memory only.</param>
    /// <param name="saveSuppressed">True while nothing may be written (developer mode's fabricated positions).</param>
    /// <param name="arrivalRadius">Metres within which a target counts as reached, read live; the default when null.</param>
    public GroundTargetTracker(
        JournalEventBus bus,
        CommanderState state,
        GroundTargetStore? store = null,
        Func<bool>? saveSuppressed = null,
        Func<double>? arrivalRadius = null)
    {
        _state = state;
        _store = store;
        _saveSuppressed = saveSuppressed;
        _arrivalRadius = arrivalRadius ?? (() => Settings.GroundTargetSettings.DefaultArrivalRadius);

        if (store?.Load() is { } data)
        {
            _targets.AddRange(data.Targets);
            _activeId = _targets.Any(t => t.Id == data.ActiveId) ? data.ActiveId : null;
            _arrivalGiven = data.ArrivalGiven;
        }

        bus.Subscribe("Status", OnStatus);
    }

    /// <summary>Goes up whenever a target or the tracked one changes, so a view can skip unchanged ticks.</summary>
    public int Version { get { lock (_gate) return _version; } }

    /// <summary>Whether the last change could not be written to disk.</summary>
    public bool SaveFailed { get; private set; }

    /// <summary>Every target, oldest first.</summary>
    public IReadOnlyList<GroundTarget> Targets { get { lock (_gate) return _targets.ToList(); } }

    /// <summary>The tracked target, or null.</summary>
    public GroundTarget? Active { get { lock (_gate) return FindActive(); } }

    /// <summary>Metres within which a target counts as reached.</summary>
    public double ArrivalRadius => _arrivalRadius();

    /// <summary>Where a target is from the live position, or null when the commander is not on its body.</summary>
    public GroundTargetFix? Fix(GroundTarget target)
        => _state.Position is { } pos && target.IsOn(_state.StarSystem, pos.BodyName)
            ? new GroundTargetFix(
                target,
                pos.BearingTo(target.Latitude, target.Longitude),
                pos.DistanceTo(target.Latitude, target.Longitude),
                pos.RelativeBearingTo(target.Latitude, target.Longitude))
            : null;

    /// <summary>
    /// Add a target and track it. Returns null when the body is blank or the coordinates are out of range.
    /// A blank name gets a numbered one.
    /// </summary>
    public GroundTarget? Add(string? name, double latitude, double longitude, string? body)
    {
        if (!IsUsable(latitude, longitude, body)) return null;
        lock (_gate)
        {
            var target = Create(Guid.NewGuid().ToString("N"), name, latitude, longitude, body!);
            _targets.Add(target);
            Activate(target.Id, arrivalGiven: false);
            Changed();
            return target;
        }
    }

    /// <summary>
    /// Save the live position as a target, or null when there is none. It is tracked at once unless
    /// another target on this body already is; the commander is standing on it, so the arrival cue waits
    /// until they have left and come back.
    /// </summary>
    public GroundTarget? MarkCurrentPosition(string? name = null)
    {
        if (_state.Position is not { BodyName: { Length: > 0 } body } pos) return null;
        lock (_gate)
        {
            var target = Create(Guid.NewGuid().ToString("N"), name, pos.Latitude, pos.Longitude, body);
            _targets.Add(target);
            if (FindActive() is not { } active || !active.IsOn(_state.StarSystem, body))
                Activate(target.Id, arrivalGiven: true);
            Changed();
            return target;
        }
    }

    /// <summary>Change a target. Moving the tracked one makes its arrival cue due again. False when it is gone or the values are unusable.</summary>
    public bool Edit(string id, string? name, double latitude, double longitude, string? body)
    {
        if (!IsUsable(latitude, longitude, body)) return false;
        lock (_gate)
        {
            var i = _targets.FindIndex(t => t.Id == id);
            if (i < 0) return false;
            var old = _targets[i];
            var target = Create(id, string.IsNullOrWhiteSpace(name) ? old.Name : name, latitude, longitude, body!);
            var sameBody = string.Equals(target.Body, old.Body, StringComparison.OrdinalIgnoreCase);
            if (sameBody) target.StarSystem = old.StarSystem;
            _targets[i] = target;
            if (id == _activeId && !(sameBody && old.Latitude.Equals(latitude) && old.Longitude.Equals(longitude)))
                _arrivalGiven = false;
            Changed();
            return true;
        }
    }

    /// <summary>Forget a target. Until the next change to the list, <see cref="UndoRemove"/> brings it back.</summary>
    public void Remove(string id)
    {
        lock (_gate)
        {
            var i = _targets.FindIndex(t => t.Id == id);
            if (i < 0) return;
            var removed = new Removed(_targets[i], i, _activeId == id, _arrivalGiven);
            _targets.RemoveAt(i);
            if (_activeId == id) _activeId = null;
            Changed();
            _removed = removed;
        }
    }

    /// <summary>The target <see cref="UndoRemove"/> would bring back, or null.</summary>
    public GroundTarget? LastRemoved { get { lock (_gate) return _removed?.Target; } }

    /// <summary>Put the last removed target back where it was, tracked again if it was tracked. False when there is none.</summary>
    public bool UndoRemove()
    {
        lock (_gate)
        {
            if (_removed is not { } r) return false;
            _targets.Insert(Math.Min(r.Index, _targets.Count), r.Target);
            if (r.WasActive) Activate(r.Target.Id, r.ArrivalGiven);
            Changed();
            return true;
        }
    }

    /// <summary>Track a target (its arrival cue is then due again), or none.</summary>
    public void Track(string? id)
    {
        lock (_gate)
        {
            if (id is not null && _targets.All(t => t.Id != id)) return;
            Activate(id, arrivalGiven: false);
            Changed();
        }
    }

    private void OnStatus(JournalEntry e)
    {
        if (e.IsHistorical || _state.Position is not { } pos) return;

        GroundTarget? reached = null;
        lock (_gate)
        {
            if (FindActive() is not { } active) return;

            if (Fix(active) is not { } fix)
            {
                // On a different body: that is leaving.
                if (pos.BodyName is not null) SetArrivalGiven(false);
            }
            else if (fix.DistanceMeters is double metres)
            {
                var radius = _arrivalRadius();
                if (metres > radius * RearmFactor) SetArrivalGiven(false);
                else if (metres <= radius && !_arrivalGiven)
                {
                    SetArrivalGiven(true);
                    reached = active;
                }
            }
        }

        if (reached is not null) Arrived?.Invoke(reached);
    }

    private GroundTarget Create(string id, string? name, double latitude, double longitude, string body)
    {
        body = body.Trim();
        name = name?.Trim() ?? "";
        if (name.Length > MaxNameLength) name = name[..MaxNameLength].TrimEnd();
        // Only a body known to be in the current system gets it; any other name stands on its own.
        var system = _state.StarSystem is { Length: > 0 } s
                     && (string.Equals(body, _state.Position?.BodyName, StringComparison.OrdinalIgnoreCase)
                         || body.StartsWith(s + " ", StringComparison.OrdinalIgnoreCase))
            ? s
            : "";
        return new GroundTarget
        {
            Id = id,
            Name = name.Length > 0 ? name : NextName(body),
            StarSystem = system,
            Body = body,
            Latitude = latitude,
            Longitude = longitude,
        };
    }

    private string NextName(string body)
    {
        for (var n = 1; ; n++)
        {
            var name = $"Target {n}";
            if (!_targets.Any(t => string.Equals(t.Body, body, StringComparison.OrdinalIgnoreCase)
                                   && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
                return name;
        }
    }

    private static bool IsUsable(double latitude, double longitude, string? body)
        => !string.IsNullOrWhiteSpace(body) && Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180;

    private GroundTarget? FindActive() => _activeId is null ? null : _targets.Find(t => t.Id == _activeId);

    private void Activate(string? id, bool arrivalGiven)
    {
        _activeId = id;
        _arrivalGiven = arrivalGiven;
    }

    private void SetArrivalGiven(bool given)
    {
        if (_arrivalGiven == given) return;
        _arrivalGiven = given;
        Save();
    }

    private void Changed()
    {
        _removed = null;
        _version++;
        Save();
    }

    /// <summary>Called under the lock, so an older snapshot can never overwrite a newer one.</summary>
    private void Save()
    {
        if (_store is null || _saveSuppressed?.Invoke() == true) return;
        SaveFailed = !_store.TrySave(new GroundTargetData
        {
            ActiveId = _activeId,
            ArrivalGiven = _arrivalGiven,
            Targets = _targets.ToList(),
        });
    }

    private sealed record Removed(GroundTarget Target, int Index, bool WasActive, bool ArrivalGiven);
}
