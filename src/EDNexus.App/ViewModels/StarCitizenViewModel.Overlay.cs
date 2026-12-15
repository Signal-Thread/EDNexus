using StarCitizen.GameLog;
using StarCitizen.Telemetry;

namespace EDNexus.App.ViewModels;

// Read-only access for the Star Citizen overlay (MainWindowViewModel.StarCitizenOverlay.cs).
public sealed partial class StarCitizenViewModel
{
    /// <summary>The latest telemetry snapshot, or null while stopped. Read on the UI thread.</summary>
    internal ScTelemetrySnapshot? OverlaySnapshot => _telemetry?.Snapshot;

    /// <summary>The Game.log session, or null while stopped. Mutated by <see cref="Refresh"/>; read it on the UI thread.</summary>
    internal StarCitizenSession? OverlaySession => IsRunning ? _session : null;
}
