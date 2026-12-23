using EDNexus.App.Resources;
using EDNexus.Core.State;

namespace EDNexus.App.ViewModels;

/// <summary>A condition that lights the dashboard's frames.</summary>
/// <param name="Text">What the header chip says.</param>
/// <param name="CardId">The card it is about.</param>
/// <param name="Critical">Whether it lights every frame rather than that card's alone.</param>
public sealed record DashboardAlert(string Text, string CardId, bool Critical);

/// <summary>Reads the alerts that hold right now out of the commander's state.</summary>
public static class DashboardAlerts
{
    /// <summary>Main tank at or below this is a warning: the same line the overlay and the spoken callout use.</summary>
    public const double FuelLow = 0.25;

    /// <summary>Main tank at or below this is critical.</summary>
    public const double FuelCritical = 0.10;

    /// <summary>The alerts that hold, critical ones first.</summary>
    public static IReadOnlyList<DashboardAlert> Read(CommanderState s)
    {
        const string ship = "ship";
        var alerts = new List<DashboardAlert>();
        if (s.IsBeingInterdicted) alerts.Add(new(AlertStrings.Interdiction, ship, true));
        if (s.IsOverheating) alerts.Add(new(AlertStrings.Overheating, ship, true));

        // Docked or landed there is no hurry, so an empty tank stays a warning.
        var fuel = s.FuelCapacity > 0 ? s.FuelMain / s.FuelCapacity : 1;
        if (fuel <= FuelCritical && s.Flight is not (FlightMode.Docked or FlightMode.Landed or FlightMode.OnFoot))
            alerts.Add(new(AlertStrings.FuelCritical, ship, true));
        else if (fuel <= FuelLow)
            alerts.Add(new(AlertStrings.FuelLow, ship, false));
        return alerts;
    }
}
