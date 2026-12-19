using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using StarCitizen.Telemetry;

namespace EDNexus.App.ViewModels;

// Pilot and law from telemetry (#378): the handle (Game.log as fallback), CrimeStat pips and history, the armistice
// badge, the seat's operator mode, and death / downed / respawn counts from the EventsFrame.
public sealed partial class StarCitizenViewModel
{
    private const int CrimeHistoryLimit = 10;
    private const int MaxCrimeStat = 5;

    private uint? _crimeStatSeen;
    private string? _crimeJurisdictionSeen;
    private long _pilotEventsSeen = -1;
    private int _telemetryRespawns;
    private string _crimeHistoryKey = "";
    private readonly List<string> _crimeHistory = new();

    /// <summary>CrimeStat in the current jurisdiction (0..5), as the HUD shows it.</summary>
    [ObservableProperty] private int _crimeStatLevel;
    /// <summary>True while the telemetry reports a CrimeStat above zero.</summary>
    [ObservableProperty] private bool _hasCrimeStat;
    /// <summary>The CrimeStat as five pips ("●●○○○"), or "Clean".</summary>
    [ObservableProperty] private string _crimeStatPips = "Clean";

    /// <summary>CrimeStat changes seen in telemetry this session, newest first ("14:02  0 → 2 · Hurston").</summary>
    public ObservableCollection<string> CrimeHistoryLines { get; } = new();

    private void ShowPilot(ScTelemetrySnapshot? snap)
    {
        CountRespawns(snap);
        if (snap?.Actor is not { } a)
        {
            HasCrimeStat = false;
            return;
        }
        if (!string.IsNullOrWhiteSpace(a.PlayerName)) Handle = a.PlayerName.Trim();
        if (a.OperatorMode is { } mode && OperatorModeName(mode) is { } name)
        {
            // Rebuilt from this snapshot (not appended) so the mode is never added twice.
            var where = a.Locomotion.Length > 0 ? a.Locomotion : None;
            Activity = (a.CrewRole.Length > 0 ? $"{where}, {a.CrewRole.ToLowerInvariant()}" : where) + " · " + name;
        }

        var rating = (int)Math.Min(a.CrimeStat, MaxCrimeStat);
        CrimeStatLevel = rating;
        HasCrimeStat = rating > 0;
        CrimeStatPips = rating == 0 ? "Clean" : new string('●', rating) + new string('○', MaxCrimeStat - rating);
        NoteCrimeStat(a, snap.ReceivedAt);
    }

    /// <summary>Adds a history line for each CrimeStat change; a first reading above zero is noted too.</summary>
    private void NoteCrimeStat(ScActor a, DateTimeOffset at)
    {
        var jurisdiction = a.Location?.Jurisdiction?.Name;
        if (_crimeStatSeen != a.CrimeStat && (_crimeStatSeen is not null || a.CrimeStat > 0))
        {
            var from = _crimeStatSeen ?? 0;
            var where = jurisdiction is not null ? " · " + jurisdiction : "";
            var moved = _crimeJurisdictionSeen != jurisdiction && _crimeStatSeen is not null ? " (new jurisdiction)" : "";
            _crimeHistory.Insert(0, $"{at.ToLocalTime().ToString("HH:mm", Inv)}  CrimeStat {from} → {a.CrimeStat}{where}{moved}");
            if (_crimeHistory.Count > CrimeHistoryLimit) _crimeHistory.RemoveAt(_crimeHistory.Count - 1);
        }
        _crimeStatSeen = a.CrimeStat;
        _crimeJurisdictionSeen = jurisdiction;
        SyncLines(CrimeHistoryLines, _crimeHistory, ref _crimeHistoryKey);
    }

    /// <summary>
    /// Respawns from the EventsFrame, and the Deaths line from the telemetry's counts (the log stopped writing kills
    /// after 4.3; its death count is kept when it is higher, e.g. deaths before EDNexus connected).
    /// </summary>
    private void CountRespawns(ScTelemetrySnapshot? snap)
    {
        if (snap is not null)
        {
            if (snap.EventCount < _pilotEventsSeen) _pilotEventsSeen = 0; // a new connection counts again
            if (_pilotEventsSeen >= 0)
                _telemetryRespawns += snap.EventsSince(_pilotEventsSeen).Count(e => e.Kind == ScTelemetryEventKind.Respawned);
            _pilotEventsSeen = snap.EventCount;
        }
        if (_telemetryRespawns == 0) return;
        var parts = new List<string> { $"{Math.Max(_session.Deaths, _telemetryDeaths)} deaths" };
        if (_telemetryDowns > 0) parts.Add($"{_telemetryDowns} downed");
        parts.Add($"{_telemetryRespawns} respawns");
        if (_session.Kills > 0) parts.Add($"{_session.Kills} kills");
        Deaths = string.Join(" · ", parts);
    }

    private static string? OperatorModeName(ScOperatorMode mode) => mode switch
    {
        ScOperatorMode.Flight => "flight mode",
        ScOperatorMode.Combat => "gunnery",
        ScOperatorMode.Turret => "turret",
        ScOperatorMode.Missile => "missiles",
        ScOperatorMode.Scanning => "scanning",
        ScOperatorMode.Mining => "mining",
        ScOperatorMode.QuantumNavigation => "quantum navigation",
        ScOperatorMode.Refuel => "refuelling",
        ScOperatorMode.Salvage => "salvage",
        _ => null,
    };

    private void ResetPilot()
    {
        _crimeStatSeen = null;
        _crimeJurisdictionSeen = null;
        _pilotEventsSeen = -1;
        _telemetryRespawns = 0;
        _crimeHistory.Clear();
        SyncLines(CrimeHistoryLines, _crimeHistory, ref _crimeHistoryKey);
    }
}
