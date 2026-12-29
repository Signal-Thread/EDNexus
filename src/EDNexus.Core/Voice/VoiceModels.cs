namespace EDNexus.Core.Voice;

/// <summary>The moments EDNexus can speak a callout for.</summary>
public enum VoiceCalloutKind
{
    /// <summary>Main tank fuel has dropped to a quarter of capacity or below.</summary>
    FuelLow,

    /// <summary>An exobiology three-sample run has just been completed (the "Analyse" step).</summary>
    ScanComplete,

    /// <summary>A colonisation shopping-list commodity is now fully covered by the cargo hold.</summary>
    ShoppingListItemAcquired,

    /// <summary>Arrived in a system with recorded planetary mining spots worth mining.</summary>
    KnownMiningSpots,

    /// <summary>The own fleet carrier's booked jump has entered pre-flight lockdown and can no longer be stopped.</summary>
    CarrierJumpLocked,

    /// <summary>The own fleet carrier's post-jump cooldown is over: another jump can be booked.</summary>
    CarrierCooldownOver,

    /// <summary>The own fleet carrier's balance has dropped below the set number of weeks of upkeep.</summary>
    CarrierLowBalance,

    /// <summary>An authority scan of the ship (cargo, crime or unknown) while stolen cargo is aboard.</summary>
    ScannedWithStolenCargo,

    /// <summary>Within the arrival radius of the tracked ground target.</summary>
    GroundTargetReached,

    /// <summary>Docked with ammunition low or empty, or with the weapons used since it was last counted.</summary>
    AmmoLow,
}

/// <summary>One spoken callout: which kind of moment it was, and the text to speak.</summary>
public sealed record VoiceCallout(VoiceCalloutKind Kind, string Text);
