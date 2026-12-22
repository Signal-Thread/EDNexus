namespace SignalThread.Orbit.Telemetry;

/// <summary>Weapon display and control settings (<c>WeaponsSettings</c>).</summary>
public sealed record ScWeaponSettings
{
    /// <summary>Weapons use a fallback convergence distance when no target is locked.</summary>
    public bool FallbackConvergenceDistance { get; init; }
    /// <summary>Magnified weapon UI overlay.</summary>
    public bool MagnifiedUi { get; init; }
    /// <summary>Precision aiming lines on the HUD.</summary>
    public bool PrecisionLines { get; init; }
    /// <summary>Weapons in a group fire one after another instead of together.</summary>
    public bool StaggeredFire { get; init; }
    /// <summary>Lead indicators account for target velocity (lag pips).</summary>
    public bool LagPips { get; init; }
    /// <summary>All weapons share one combined lead indicator.</summary>
    public bool SinglePip { get; init; }
    /// <summary>Lead indicators fade with hit probability.</summary>
    public bool FadingPips { get; init; }
    /// <summary>Gimbals locked forward.</summary>
    public bool GimbalsLocked { get; init; }
}

/// <summary>One weapon (<c>WeaponState</c>).</summary>
/// <param name="Name">Display name, e.g. "CF-227 Badger Laser Repeater".</param>
/// <param name="Powered">The weapon has power.</param>
/// <param name="Ready">Ready to fire (powered, not blocked by safety...).</param>
/// <param name="InPreset">Part of the active preset group.</param>
public sealed record ScWeapon(string Name, bool Powered, bool Ready, bool InPreset);

/// <summary>Manned turret state (<c>TurretFrame</c>), present while the player operates a manned turret.</summary>
/// <param name="LightAmplification">Night vision on the turret canopy.</param>
public sealed record ScTurret(bool LightAmplification);

/// <summary>Resistance and damping for one axis (0..1 each).</summary>
public readonly record struct ScAxisFeedback(float Resistance, float Damping);

/// <summary>Force feedback for three axes.</summary>
public readonly record struct ScFeedbackAxes(ScAxisFeedback X, ScAxisFeedback Y, ScAxisFeedback Z);

/// <summary>Force feedback for input devices (<c>ForceFeedbackFrame</c>). CIG notes that 5.0 does not fill it yet.</summary>
/// <param name="Angular">Rotational axes: x = pitch, y = roll, z = yaw.</param>
/// <param name="Linear">Translational axes: x = lateral, y = longitudinal, z = vertical.</param>
/// <param name="Gunfire">Weapon recoil intensity, 0..1.</param>
/// <param name="StickShaker">Stall / danger warning intensity, 0..1.</param>
public sealed record ScForceFeedback(ScFeedbackAxes Angular, ScFeedbackAxes Linear, float Gunfire, float StickShaker);
