using StarCitizen.GameLog;
using StarCitizen.Telemetry;

namespace EDNexus.App.ViewModels;

// EXPERIMENTAL Star Citizen mode: read-only access to the raw picture for the Discord presence
// (MainWindowViewModel.StarCitizenDiscord.cs). Kept in its own file so the dashboard can change freely.
public sealed partial class StarCitizenViewModel
{
    /// <summary>The Game.log session. UI thread only: <see cref="Refresh"/> mutates it there.</summary>
    internal StarCitizenSession PresenceSession => _session;

    /// <summary>The latest telemetry snapshot while the stream is live (as of the last <see cref="Refresh"/>), else null.</summary>
    internal ScTelemetrySnapshot? PresenceTelemetry => TelemetryLive && _telemetry is { } t ? t.Snapshot : null;
}
