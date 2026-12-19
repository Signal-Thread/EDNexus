using StarCitizen.Telemetry;

namespace EDNexus.App.Services.StarCitizen;

/// <summary>
/// Developer mode for the Action pad: a plausible list of allowed actions, and presses that are answered
/// without reaching any game. Only used with developer mode on.
/// </summary>
public sealed class ScSampleGameActions : IScGameActions
{
    private static readonly ScTriggerableAction[] Sample =
    [
        new("v_lights", "vehicle_general", false),
        new("v_toggle_landing_system", "vehicle_general", false),
        new("v_toggle_all_doors", "vehicle_general", false),
        new("v_toggle_all_doorlocks", "vehicle_general", false),
        new("v_power_toggle_shields", "vehicle_power", false),
        new("v_power_toggle_weapons", "vehicle_power", false),
        new("v_toggle_quantum_mode", "vehicle_quantum", false),
        new("v_invoke_ping", "vehicle_scanning", true),
    ];

    /// <inheritdoc />
    public Task<ScActionList> ListAsync(CancellationToken ct = default)
        => Task.FromResult(new ScActionList(ScActionOutcome.Ok, Sample, null));

    /// <inheritdoc />
    public Task<ScActionResult> TriggerAsync(string actionName, uint? holdMs = null, CancellationToken ct = default)
        => Task.FromResult(Sample.Any(a => a.Name == actionName)
            ? new ScActionResult(actionName, ScActionOutcome.Ok, "Developer mode: not sent to the game.")
            : new ScActionResult(actionName, ScActionOutcome.NotListed, ScGameActions.Describe(ScActionOutcome.NotListed, null)));
}
