using CommunityToolkit.Mvvm.ComponentModel;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

// Vitals and environment (#381): air pressure, ambient radiation and intoxication on the Vitals card. Units and
// display rules follow the official field catalog: pressure arrives in atmospheres and is shown in hPa,
// radiation is a bare rate to three decimals with 0.3 / 0.7 / 1.5 as warning / danger / critical.
public sealed partial class StarCitizenViewModel
{
    [ObservableProperty] private string _pressure = None;
    [ObservableProperty] private string _radiation = None;
    /// <summary>Radiation is at or above the catalog's warning level.</summary>
    [ObservableProperty] private bool _radiationWarning;
    [ObservableProperty] private string _intoxication = None;
    /// <summary>Intoxicated or overdosed.</summary>
    [ObservableProperty] private bool _intoxicationWarning;

    private void ShowVitals(ScTelemetrySnapshot? snap)
    {
        if (snap?.Actor is not { } a)
        {
            // No actor part (not spawned, or back from developer mode's sample data): nothing to show.
            Pressure = Radiation = Intoxication = None;
            RadiationWarning = IntoxicationWarning = false;
            return;
        }
        Pressure = PressureText(a.Pressure);
        Radiation = RadiationText(a.Radiation);
        RadiationWarning = float.IsFinite(a.Radiation) && a.Radiation >= 0.3f;
        Intoxication = IntoxicationText(a.IntoxicationLevel);
        IntoxicationWarning = a.IntoxicationLevel >= ScIntoxication.Intoxicated;
    }

    /// <summary>"1013 hPa (1.00 atm)"; 0 is "not sent" to proto3, so it reads as unknown.</summary>
    internal static string PressureText(float atm)
        => float.IsFinite(atm) && atm > 0 ? $"{(atm * 1013.25f).ToString("0", Inv)} hPa ({atm.ToString("0.00", Inv)} atm)" : None;

    /// <summary>"0.120 · caution" with the catalog's bands; 0 reads "None".</summary>
    internal static string RadiationText(float rate)
    {
        if (!float.IsFinite(rate) || rate <= 0) return "None";
        var band = rate switch
        {
            >= 1.5f => "critical",
            >= 0.7f => "dangerous",
            >= 0.3f => "elevated",
            _ => "low",
        };
        return $"{rate.ToString("0.000", Inv)} · {band}";
    }

    internal static string IntoxicationText(ScIntoxication level) => level switch
    {
        ScIntoxication.Mild => "Mild",
        ScIntoxication.Intoxicated => "Intoxicated",
        ScIntoxication.Overdosed => "Overdosed",
        _ => "Sober",
    };
}
