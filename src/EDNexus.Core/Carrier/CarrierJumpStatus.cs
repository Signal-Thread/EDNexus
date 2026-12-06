using EDNexus.Core.Overlay;
using EDNexus.Core.State;

namespace EDNexus.Core.Carrier;

/// <summary>Where the own carrier is in its jump cycle, for one status line on the card and in the CLI.</summary>
public static class CarrierJumpStatus
{
    /// <summary>
    /// The jump line: a booked jump counting down (locked in for the last
    /// <see cref="CarrierUpkeepTable.JumpLockdownLead"/>), then the cooldown after it, else "ready". Times
    /// the same way the overlay does (<see cref="OverlayContentBuilder.CarrierCooldown"/> from the booked
    /// departure). Null when no carrier is known.
    /// </summary>
    public static string? Describe(CommanderState state, DateTimeOffset now, CarrierUpkeepTable? table = null)
    {
        if (state.CarrierId is null) return null;
        table ??= CarrierUpkeepTable.Default;

        if (state.CarrierPendingSystem is { Length: > 0 } destination)
        {
            if (state.CarrierPendingDeparture is not { } departure)
                return CarrierText.Format(CarrierText.JumpBookedNoTime, destination);
            if (now < departure)
            {
                var left = CarrierText.Countdown(departure - now);
                return departure - now <= table.JumpLockdownLead
                    ? CarrierText.Format(CarrierText.JumpLocked, destination, left)
                    : CarrierText.Format(CarrierText.JumpBooked, destination, departure.ToLocalTime(), left);
            }
            return Cooldown(departure, now);
        }

        return state.CarrierLastJumpTime is { } jumped ? Cooldown(jumped, now) : CarrierText.ReadyToJump;
    }

    private static string Cooldown(DateTimeOffset jumped, DateTimeOffset now)
    {
        var left = jumped + OverlayContentBuilder.CarrierCooldown - now;
        return left > TimeSpan.Zero
            ? CarrierText.Format(CarrierText.Cooldown, CarrierText.Countdown(TimeSpan.FromSeconds(Math.Ceiling(left.TotalSeconds))))
            : CarrierText.ReadyToJump;
    }
}
