using System.Globalization;
using System.Resources;

namespace EDNexus.App.Resources;

/// <summary>
/// Typed access to <c>TradeRouteStrings.resx</c>: the Trade card's route planner text. Looked up per call
/// against <see cref="CultureInfo.CurrentUICulture"/>, so adding a translated <c>.resx</c> is all a new
/// language needs. Bind from XAML with <c>{x:Static res:TradeRouteStrings.Plot}</c>.
/// </summary>
public static class TradeRouteStrings
{
    private static readonly ResourceManager Resources =
        new("EDNexus.App.Resources.TradeRouteStrings", typeof(TradeRouteStrings).Assembly);

    public static string ModeCommodity => Get(nameof(ModeCommodity));
    public static string ModeRoute => Get(nameof(ModeRoute));
    public static string Intro => Get(nameof(Intro));
    public static string StartSystem => Get(nameof(StartSystem));
    public static string StartStation => Get(nameof(StartStation));
    public static string SystemPlaceholder => Get(nameof(SystemPlaceholder));
    public static string StationPlaceholder => Get(nameof(StationPlaceholder));
    public static string Cargo => Get(nameof(Cargo));
    public static string Capital => Get(nameof(Capital));
    public static string Hops => Get(nameof(Hops));
    public static string HopDistance => Get(nameof(HopDistance));
    public static string LargePad => Get(nameof(LargePad));
    public static string Planetary => Get(nameof(Planetary));
    public static string FleetCarriers => Get(nameof(FleetCarriers));
    public static string Unique => Get(nameof(Unique));
    public static string Plot => Get(nameof(Plot));
    public static string Copy => Get(nameof(Copy));
    public static string CopyTip => Get(nameof(CopyTip));
    public static string NeedStart => Get(nameof(NeedStart));
    public static string NeedCargo => Get(nameof(NeedCargo));
    public static string NeedCapital => Get(nameof(NeedCapital));
    public static string NeedHopDistance => Get(nameof(NeedHopDistance));
    public static string NoRoute => Get(nameof(NoRoute));

    /// <summary>"Copied “{system}”."</summary>
    public static string Copied(string system) => Format(nameof(Copied), ("system", system));

    /// <summary>"Hops must be a whole number from 1 to {max}."</summary>
    public static string NeedHops(int max) => Format(nameof(NeedHops), ("max", max));

    /// <summary>"Plotting up to {hops} hops from {station} …"</summary>
    public static string Plotting(int hops, string station) => Format(nameof(Plotting), ("hops", hops), ("station", station));

    /// <summary>"Couldn't plot a route: {error}"</summary>
    public static string Failed(string error) => Format(nameof(Failed), ("error", error));

    /// <summary>"{legs} legs · {profit} cr profit · {distance} ly · via {source}"</summary>
    public static string Summary(int legs, long profit, double distanceLy, string source)
        => Format(nameof(Summary), ("legs", legs), ("profit", profit.ToString("N0", CultureInfo.CurrentCulture)),
            ("distance", distanceLy.ToString("0.0", CultureInfo.CurrentCulture)), ("source", source));

    /// <summary>"{from} → {to}" for a leg's stations.</summary>
    public static string LegRoute(string from, string to) => Format(nameof(LegRoute), ("from", from), ("to", to));

    /// <summary>"{from} → {to}" for a leg's systems.</summary>
    public static string LegSystems(string from, string to) => Format(nameof(LegSystems), ("from", from), ("to", to));

    /// <summary>"{distance} ly · {arrival} Ls from star"</summary>
    public static string LegDetail(double distanceLy, double arrivalLs)
        => Format(nameof(LegDetail), ("distance", distanceLy.ToString("0.0", CultureInfo.CurrentCulture)),
            ("arrival", arrivalLs.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"{tons} t"</summary>
    public static string CargoTons(int tons) => Format(nameof(CargoTons), ("tons", tons.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"buy {buy} · sell {sell}"</summary>
    public static string CargoPrices(int buy, int sell)
        => Format(nameof(CargoPrices), ("buy", buy.ToString("N0", CultureInfo.CurrentCulture)), ("sell", sell.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"+{profit} cr"</summary>
    public static string CargoProfit(long profit) => Format(nameof(CargoProfit), ("profit", profit.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"+{profit} cr · total {running} cr"</summary>
    public static string LegProfit(long profit, long running)
        => Format(nameof(LegProfit), ("profit", profit.ToString("N0", CultureInfo.CurrentCulture)), ("running", running.ToString("N0", CultureInfo.CurrentCulture)));

    /// <summary>"prices 5h old", or empty when the age is unknown.</summary>
    public static string PriceAge(TimeSpan? age) => age switch
    {
        null => "",
        { TotalMinutes: < 60 } a => Format("AgeMinutes", ("n", Math.Max(0, (int)a.TotalMinutes))),
        { TotalHours: < 24 } a => Format("AgeHours", ("n", (int)a.TotalHours)),
        var a => Format("AgeDays", ("n", (int)a.Value.TotalDays)),
    };

    private static string Get(string key) => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    private static string Format(string key, params (string Name, object? Value)[] args)
        => ShipCardStrings.Fill(Get(key), args);
}
