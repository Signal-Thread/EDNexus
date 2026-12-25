using Nexus.Core.Settings;
using Nexus.UI.Telemetry;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;

namespace OrbitOS.App.Telemetry;

/// <summary>
/// OrbitOS's opt-in crash reports, and the client its opt-in usage statistics (<see cref="UsageMetrics"/>) go through. The Star Citizen Developer Terms (section 5) keep telemetry on the player's device and
/// the passphrase out of crash reports, and an error message can quote whatever the code was working on. So only
/// the error's type, its stack trace and which part of the app failed are sent; the message stays in the local log.
/// </summary>
public sealed class CrashReporting : CrashReporter
{
    /// <summary>Creates the client. It sends nothing until <see cref="CrashReporter.TryStart"/>.</summary>
    public CrashReporting() : base(OrbitOSApp.Identity) { }

    /// <inheritdoc />
    protected override bool SendsExceptionText => false;

    /// <summary>A note at every start is a usage statistic, and agreeing to crash reports is not agreeing to those.</summary>
    protected override bool SendsReleaseHealth => false;

    /// <summary>The passphrase, in case it turns up in what is left.</summary>
    protected override IEnumerable<string?> SensitiveValues(NexusSettings? settings) =>
        [(settings as OrbitOSSettings)?.TelemetryPassphrase, StarCitizenViewModel.LastPassphrase];
}
