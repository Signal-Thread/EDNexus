using CommunityToolkit.Mvvm.ComponentModel;
using EDNexus.App.Services.StarCitizen;
using StarCitizen.Telemetry;

namespace EDNexus.App.ViewModels;

// Location, jurisdiction and quantum travel from telemetry (#376). The Location card's breadcrumb, jurisdiction and
// armistice come from ActorState.location when it is known; monitored space and private property exist only in the
// Game.log. The Flight card gets the quantum drive: state, spool and calibration, destination, ETA and distance.
public sealed partial class StarCitizenViewModel
{
    private string? _localId, _jurisdictionId;
    private bool _locationSeen;

    // --- quantum drive (Flight card)
    /// <summary>True while the vehicle reports a quantum drive.</summary>
    [ObservableProperty] private bool _hasQuantumDrive;
    /// <summary>"Idle", "Aligning", "Traveling"...</summary>
    [ObservableProperty] private string _quantumStatus = None;
    /// <summary>True while spooling and calibrating (the progress bars show).</summary>
    [ObservableProperty] private bool _quantumAligning;
    /// <summary>Spool progress, 0..100.</summary>
    [ObservableProperty] private double _quantumSpool;
    /// <summary>Calibration progress toward the target, 0..100.</summary>
    [ObservableProperty] private double _quantumCalibration;
    /// <summary>The drive's destination, or a dash.</summary>
    [ObservableProperty] private string _quantumTarget = None;
    /// <summary>Countdown to arrival ("1:23"), or a dash outside travel.</summary>
    [ObservableProperty] private string _quantumEta = None;
    /// <summary>Distance left in HUD units ("12.35 Gm"), or a dash outside travel.</summary>
    [ObservableProperty] private string _quantumDistance = None;

    // --- law (Location and Pilot cards)
    /// <summary>True inside an armistice zone (telemetry first, Game.log as fallback).</summary>
    [ObservableProperty] private bool _inArmistice;

    private void ShowLocation(ScTelemetrySnapshot? snap, DateTimeOffset now)
    {
        InArmistice = _session.InArmistice == true;
        if (snap?.Actor?.Location is { } loc && loc.Hierarchy.Count > 0)
        {
            Location = loc.Path;
            Jurisdiction = loc.Jurisdiction?.Name ?? "Outside any jurisdiction";
            InArmistice = loc.ArmisticeZone;
            var zones = new List<string>();
            if (loc.ArmisticeZone) zones.Add("Armistice");
            if (_session.InMonitoredSpace is { } m) zones.Add(m ? "Monitored" : "Unmonitored");
            if (_session.OnPrivateProperty == true) zones.Add("Private property");
            Zones = zones.Count == 0 ? None : string.Join(" · ", zones);
            NoteLocationChanges(loc, snap.ReceivedAt);
        }
        ShowQuantum(snap, now);
    }

    /// <summary>Timeline entries for a new place or jurisdiction; the first location seen is the baseline, not news.</summary>
    private void NoteLocationChanges(ScLocation loc, DateTimeOffset at)
    {
        var local = loc.Local!;
        var jurisdiction = loc.Jurisdiction;
        if (_locationSeen)
        {
            if (local.Id != _localId) AddTimelineOnce("location", at, "Arrived at " + local.Name, fromTelemetry: true);
            if (jurisdiction is not null && jurisdiction.Id != _jurisdictionId)
                AddTimelineOnce("jurisdiction", at, "Entered " + jurisdiction.Name + " jurisdiction", fromTelemetry: true);
        }
        _locationSeen = true;
        _localId = local.Id;
        _jurisdictionId = jurisdiction?.Id;
    }

    private void ShowQuantum(ScTelemetrySnapshot? snap, DateTimeOffset now)
    {
        if (snap?.Vehicle?.QuantumTravel is not { } qt)
        {
            HasQuantumDrive = false;
            QuantumAligning = false;
            return;
        }
        HasQuantumDrive = true;
        QuantumStatus = qt.State switch
        {
            ScQuantumState.Off => "Off",
            ScQuantumState.Idle => "Ready",
            ScQuantumState.Aligning => "Aligning",
            ScQuantumState.Traveling => "Traveling",
            ScQuantumState.Cooldown => "Cooling down",
            _ => None,
        };
        QuantumAligning = qt.State == ScQuantumState.Aligning;
        QuantumSpool = Math.Clamp(qt.SpoolRatio, 0, 1) * 100;
        QuantumCalibration = Math.Clamp(qt.CalibrationRatio, 0, 1) * 100;
        QuantumTarget = qt.Destination?.Name ?? None;

        var traveling = qt.State == ScQuantumState.Traveling;
        // The ETA is as of the frame; count it down between frames so the card ticks.
        var eta = traveling && qt.EtaSeconds is { } e ? e - (now - snap.ReceivedAt).TotalSeconds : (double?)null;
        QuantumEta = eta is { } left ? ScHudFormat.Duration(left) : None;
        QuantumDistance = traveling && qt.RemainingDistanceMeters is { } d ? ScHudFormat.Distance(d) : None;

        if (traveling)
        {
            var parts = new List<string> { qt.Destination is { } to ? "Traveling to " + to.Name : "In quantum travel" };
            if (eta is not null) parts.Add(QuantumEta);
            if (QuantumDistance != None) parts.Add(QuantumDistance);
            Quantum = string.Join(" · ", parts);
        }
        else if (qt.State == ScQuantumState.Aligning)
            Quantum = qt.Destination is { } to ? "Aligning to " + to.Name : "Aligning";
    }

    private void ResetLocation()
    {
        _localId = _jurisdictionId = null;
        _locationSeen = false;
    }
}
