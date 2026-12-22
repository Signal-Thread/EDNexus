namespace SignalThread.Orbit.Telemetry;

/// <summary>The state a game action toggles, read from the telemetry snapshot.</summary>
/// <param name="Text">Short state for a button ("On", "Deployed", "Locked", "Aligning"...).</param>
/// <param name="IsOn">True when the toggled thing is on/deployed/open/locked; null when not a plain on/off state.</param>
public readonly record struct ScActionState(string Text, bool? IsOn);

/// <summary>
/// Maps a game action to the telemetry that shows its effect (lights, landing gear, doors, door locks, VTOL,
/// power groups, quantum drive), so an action button can show the current state. Display only: nothing here
/// ever triggers an action.
/// </summary>
public static class ScActionMirror
{
    /// <summary>
    /// The state <paramref name="actionName"/> controls, from <paramref name="snapshot"/>; null when the action
    /// has no obvious telemetry counterpart, or the current vehicle does not report it.
    /// </summary>
    public static ScActionState? For(string actionName, ScTelemetrySnapshot? snapshot)
    {
        if (snapshot?.Vehicle is not { } v) return null;
        switch (actionName)
        {
            case "v_lights": return OnOff(v.LightsOn);
            case "v_toggle_landing_system": return Deployment(v.GearState);
            case "v_vtol_toggle": return Deployment(v.VtolState);
            case "v_toggle_all_doors":
                return v.DoorState?.Open switch
                {
                    ScDoorOpenState.Open => new ScActionState("Open", true),
                    ScDoorOpenState.Closed => new ScActionState("Closed", false),
                    _ => null,
                };
            case "v_toggle_all_doorlocks":
                return v.DoorState?.Lock switch
                {
                    ScDoorLockState.Locked => new ScActionState("Locked", true),
                    ScDoorLockState.Unlocked => new ScActionState("Unlocked", false),
                    _ => null,
                };
            case "v_power_toggle": return v.Powered is { } p ? OnOff(p) : null;
            case "v_power_toggle_shields": return v.PowerGroups is { } s ? OnOff(s.ShieldGenerators) : null;
            case "v_power_toggle_weapons": return v.PowerGroups is { } w ? OnOff(w.Weapons) : null;
            case "v_power_toggle_thrusters": return v.PowerGroups is { } t ? OnOff(t.Engines) : null;
        }
        if (actionName.Contains("quantum", StringComparison.OrdinalIgnoreCase) && v.QuantumTravel is { } qt)
            return qt.State switch
            {
                ScQuantumState.Off => new ScActionState("Off", false),
                ScQuantumState.Idle => new ScActionState("Ready", null),
                ScQuantumState.Aligning => new ScActionState("Aligning", true),
                ScQuantumState.Traveling => new ScActionState("Traveling", true),
                ScQuantumState.Cooldown => new ScActionState("Cooling down", null),
                _ => null,
            };
        return null;
    }

    private static ScActionState OnOff(bool on) => new(on ? "On" : "Off", on);

    private static ScActionState? Deployment(ScDeployment? d) => d switch
    {
        ScDeployment.Deployed => new ScActionState("Deployed", true),
        ScDeployment.Retracted => new ScActionState("Retracted", false),
        ScDeployment.Deploying => new ScActionState("Deploying", true),
        ScDeployment.Retracting => new ScActionState("Retracting", false),
        _ => null,
    };
}
