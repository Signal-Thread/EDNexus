namespace SignalThread.Orbit.Telemetry;

// The journey alerts: quantum arrival, the tracked contract (objectives and time left), CrimeStat and armistice.
// Most are one-off notices (returned once, never listed in Active); a CrimeStat is a condition that holds.
public sealed partial class ScAlertMonitor
{
    /// <summary>An ETA at or below this (seconds) when travel ends counts as an arrival, not an interruption.</summary>
    private const float ArrivalEtaSeconds = 15;

    private static readonly TimeSpan FiveMinutes = TimeSpan.FromMinutes(5), OneMinute = TimeSpan.FromMinutes(1);

    private bool? _inArmistice;
    private uint? _crimeStat;
    private string? _crimeJurisdiction;
    private ScQuantumState _quantumState;
    private string? _quantumDestination;
    private float? _lastEta;
    private string? _contractKey;
    private uint _objectivesDone;
    private bool _warnedFive, _warnedOne;

    private void ResetJourney()
    {
        _inArmistice = null;
        _crimeStat = null;
        _crimeJurisdiction = null;
        _quantumState = ScQuantumState.Unknown;
        _quantumDestination = null;
        _lastEta = null;
        _contractKey = null;
        _objectivesDone = 0;
        _warnedFive = _warnedOne = false;
    }

    /// <summary>
    /// The destination the jump-reserve check warns about: the drive's own target while it reports one (set only
    /// while aligning or traveling), else the Game.log's pending destination for vehicles without quantum telemetry.
    /// </summary>
    private static string? JumpDestination(ScVehicle v, string? fromLog)
        => v.QuantumTravel is { } qt ? qt.Destination?.Name : fromLog;

    private void UpdateJourney(ScTelemetrySnapshot snapshot, List<ScAlert> raised)
    {
        if (snapshot.Actor is { } a)
        {
            Armistice(a.Location, raised);
            CrimeStat(a, raised);
            Contract(a.TrackedContract, snapshot.ReceivedAt, raised);
        }
        Quantum(snapshot.Vehicle?.QuantumTravel, raised);
    }

    private void Armistice(ScLocation? location, List<ScAlert> raised)
    {
        if (location is null) return; // unknown (loading, respawning): keep the last state
        var inside = location.ArmisticeZone;
        if (_inArmistice is { } was && was != inside)
        {
            if (inside) Notify(ScAlertKind.ArmisticeEntered, "Entered armistice zone", raised);
            else Notify(ScAlertKind.ArmisticeLeft, "Left armistice zone", raised);
        }
        _inArmistice = inside;
    }

    private void CrimeStat(ScActor a, List<ScAlert> raised)
    {
        var rating = a.CrimeStat;
        var jurisdiction = a.Location?.Jurisdiction?.Id;
        var sameJurisdiction = _crimeJurisdiction == jurisdiction;
        var previous = _crimeStat;
        _crimeStat = rating;
        _crimeJurisdiction = jurisdiction;

        if (rating == 0)
        {
            Clear(ScAlertKind.CrimeStatRaised);
            // The rating is per jurisdiction: a 0 after crossing a border is not a pardon.
            if (previous is > 0 && sameJurisdiction) Notify(ScAlertKind.CrimeStatCleared, "CrimeStat cleared", raised);
            return;
        }
        var text = $"CrimeStat {rating}";
        if (previous is null || rating > previous)
        {
            _active.Remove(ScAlertKind.CrimeStatRaised);
            Raise(ScAlertKind.CrimeStatRaised, text, true, raised);
        }
        else if (rating != previous) _active[ScAlertKind.CrimeStatRaised] = new ScAlert(ScAlertKind.CrimeStatRaised, text, true);
    }

    private void Contract(ScTrackedContract? tracked, DateTimeOffset now, List<ScAlert> raised)
    {
        if (tracked is null) { _contractKey = null; return; }
        if (tracked.Details is not { } d) return; // a new revision whose details have not arrived: keep the last

        var key = d.ContractId ?? d.Title ?? ""; // "" (not null) for an unnamed contract: null means none seen yet
        var left = d.EndsAt is { } end ? end - now : (TimeSpan?)null;
        if (key != _contractKey)
        {
            // Newly tracked: no notices for what already happened, or for deadlines already inside the window.
            _contractKey = key;
            _objectivesDone = d.ObjectivesCompleted;
            _warnedFive = left <= FiveMinutes;
            _warnedOne = left <= OneMinute;
            return;
        }

        if (d.ObjectivesCompleted > _objectivesDone)
        {
            var text = d.ObjectivesTotal > 0 && d.ObjectivesCompleted >= d.ObjectivesTotal
                ? "All contract objectives complete"
                : $"Objective complete, {d.ObjectivesCompleted} of {d.ObjectivesTotal}";
            Notify(ScAlertKind.ContractObjectiveDone, text, raised);
        }
        _objectivesDone = d.ObjectivesCompleted;

        if (left is not { } l || l <= TimeSpan.Zero) return;
        if (l <= OneMinute && !_warnedOne)
        {
            _warnedOne = _warnedFive = true;
            Notify(ScAlertKind.ContractOneMinute, "One minute left on the contract", raised, critical: true);
        }
        else if (l <= FiveMinutes && !_warnedFive)
        {
            _warnedFive = true;
            Notify(ScAlertKind.ContractFiveMinutes, "Five minutes left on the contract", raised);
        }
    }

    private void Quantum(ScQuantumTravel? qt, List<ScAlert> raised)
    {
        if (qt is null)
        {
            _quantumState = ScQuantumState.Unknown;
            _quantumDestination = null;
            _lastEta = null;
            return;
        }
        if (_quantumState == ScQuantumState.Traveling && qt.State != ScQuantumState.Traveling && _lastEta is <= ArrivalEtaSeconds)
            Notify(ScAlertKind.QuantumArrived, _quantumDestination is { } at ? "Arrived at " + at : "Quantum travel complete", raised);

        if (qt.State is ScQuantumState.Aligning or ScQuantumState.Traveling)
        {
            if (qt.Destination is { } d) _quantumDestination = d.Name;
        }
        else _quantumDestination = null;

        // The ETA "clears early if the travel ends early"; one that clears when nearly there still counts as arrival.
        _lastEta = qt.State != ScQuantumState.Traveling ? null
            : qt.EtaSeconds ?? (_lastEta is <= ArrivalEtaSeconds ? _lastEta : null);
        _quantumState = qt.State;
    }

    /// <summary>A one-off notice: returned with the raised alerts but not kept in <see cref="Active"/>.</summary>
    private static void Notify(ScAlertKind kind, string text, List<ScAlert> raised, bool critical = false)
        => raised.Add(new ScAlert(kind, text, critical));
}
