using System.Globalization;
using System.Resources;
using EDNexus.Core.Session;

namespace EDNexus.App.Resources;

/// <summary>
/// Typed access to <c>ExplorationSessionCardStrings.resx</c>: every player-facing string on the
/// Exploration Session card. Looked up per call against <see cref="CultureInfo.CurrentUICulture"/>, so
/// adding a translated <c>.resx</c> is all a new language needs. Formats use named placeholders so a
/// translation can reorder them; numbers are formatted in <see cref="CultureInfo.CurrentCulture"/>.
/// </summary>
public static class ExplorationSessionCardStrings
{
    private static readonly ResourceManager Resources =
        new("EDNexus.App.Resources.ExplorationSessionCardStrings", typeof(ExplorationSessionCardStrings).Assembly);

    /// <summary>A plain label or heading, by resource key (e.g. "Jumps", "SessionHeader").</summary>
    public static string Get(string key)
        => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    /// <summary>"Since {time}"</summary>
    public static string Since(DateTimeOffset at)
        => Format("SinceFormat", ("time", at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));

    /// <summary>"{credits} cr" with a short figure such as 12.4M.</summary>
    public static string Credits(long credits)
        => Format("CreditsFormat", ("credits", SessionFormat.Compact(credits)));

    /// <summary>"Scans {scans} · mapping {mapping}"</summary>
    public static string ScanMapSplit(long scans, long mapping)
        => Format("ScanMapSplitFormat", ("scans", Credits(scans)), ("mapping", Credits(mapping)));

    /// <summary>"{scanned} / {total}"</summary>
    public static string ScannedOfTotal(int scanned, int total)
        => Format("ScannedOfTotalFormat", ("scanned", Count(scanned)), ("total", Count(total)));

    /// <summary>"K4 Va star"; subclass and luminosity may be missing.</summary>
    public static string StarClass(string type, int? subclass, string? luminosity)
        => Format("StarClassFormat",
            ("type", type),
            ("subclass", subclass?.ToString(CultureInfo.CurrentCulture) ?? ""),
            ("luminosity", luminosity ?? "")).Replace("  ", " ");

    /// <summary>"1,234 ls"</summary>
    public static string LightSeconds(double ls) => Format("LightSecondsFormat", ("ls", ls.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"123.4 ly"</summary>
    public static string LightYears(double ly) => Format("LightYearsFormat", ("ly", ly.ToString("N1", CultureInfo.CurrentCulture)));

    /// <summary>"0.12 Earth masses" or "1.05 solar masses".</summary>
    public static string Mass(double mass, bool star)
        => Format(star ? "SolarMassesFormat" : "EarthMassesFormat", ("mass", mass.ToString(mass < 0.01 ? "0.####" : "N2", CultureInfo.CurrentCulture)));

    /// <summary>"2,345 km"</summary>
    public static string Kilometres(double km) => Format("KilometresFormat", ("km", km.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"0.45 g"</summary>
    public static string Gravity(double g) => Format("GravityFormat", ("g", g.ToString("N2", CultureInfo.CurrentCulture)));

    /// <summary>"182 K"</summary>
    public static string Kelvin(double k) => Format("KelvinFormat", ("k", k.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"0.03 atm"</summary>
    public static string Atmospheres(double atm)
        => Format("AtmospheresFormat", ("atm", atm.ToString(atm is > 0 and < 0.01 ? "0.####" : "N2", CultureInfo.CurrentCulture)));

    /// <summary>"Geological ×3"</summary>
    public static string Signal(string type, int count) => Format("SignalFormat", ("type", type), ("count", Count(count)));

    /// <summary>"Scan 1.2k cr"</summary>
    public static string StarValue(long scan) => Format("StarValueFormat", ("scan", Credits(scan)));

    /// <summary>"Scan 1.2k cr · mapped 4.5k cr"</summary>
    public static string PlanetValue(long scan, long mapped)
        => Format("PlanetValueFormat", ("scan", Credits(scan)), ("mapped", Credits(mapped)));

    /// <summary>A plain count with group separators.</summary>
    public static string Count(long value) => value.ToString("N0", CultureInfo.CurrentCulture);

    private static string Format(string key, params (string Name, object? Value)[] args)
        => ShipCardStrings.Fill(Get(key), args);
}
