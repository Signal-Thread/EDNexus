namespace EDNexus.Core.Carrier;

/// <summary>
/// The carrier bank as of the last <c>CarrierStats.Finance</c>, <c>CarrierFinance</c> or
/// <c>CarrierBankTransfer</c>. Upkeep is paid out of <see cref="CarrierBalance"/>; the reserve is the
/// share the commander set aside for it, and <see cref="AvailableBalance"/> is what is left for buy
/// orders. Local only: it never reaches the Twitch card or Discord.
/// </summary>
/// <param name="CarrierBalance">Total credits in the carrier bank.</param>
/// <param name="ReserveBalance">Credits reserved for upkeep. Null when the event did not say.</param>
/// <param name="AvailableBalance">Credits free for buy orders. Null when the event did not say.</param>
/// <param name="ReservePercent">The reserve the commander set, as a percentage. Null when not reported.</param>
/// <param name="TaxRates">Service id (the suffix of <c>TaxRate_*</c>, e.g. "refuel") → tariff percent.</param>
/// <param name="AsOf">Timestamp of the event the figures came from.</param>
public sealed record CarrierFinanceSnapshot(
    long CarrierBalance,
    long? ReserveBalance,
    long? AvailableBalance,
    double? ReservePercent,
    IReadOnlyDictionary<string, double> TaxRates,
    DateTimeOffset AsOf);

/// <summary>Whether a carrier service is installed, and if so running or suspended.</summary>
public enum CarrierServiceState
{
    /// <summary>Not installed (<c>Activated: false</c>, or a <c>Deactivate</c>). Costs nothing.</summary>
    NotInstalled,

    /// <summary>Installed and running (<c>Enabled: true</c>, or a <c>Resume</c>/<c>Activate</c>).</summary>
    Active,

    /// <summary>Installed but suspended (<c>Enabled: false</c>, or a <c>Pause</c>). Costs a retainer.</summary>
    Paused,
}

/// <summary>One carrier service and the crew member running it, from <c>CarrierStats.Crew</c>.</summary>
/// <param name="Role">The journal's <c>CrewRole</c> symbol, e.g. "Refuel" or "VistaGenomics".</param>
/// <param name="State">Installed and running, suspended, or not installed.</param>
/// <param name="CrewName">The officer's name, when the journal gave one.</param>
public sealed record CarrierService(string Role, CarrierServiceState State, string? CrewName);

/// <summary>Who may dock at the carrier, from <c>CarrierStats</c> or <c>CarrierDockingPermission</c>.</summary>
/// <param name="Access">The journal's <c>DockingAccess</c>: "all", "none", "friends", "squadron" or "squadronfriends".</param>
/// <param name="AllowNotorious">Whether commanders with a notorious status may dock.</param>
public sealed record CarrierDocking(string Access, bool AllowNotorious);

/// <summary>A decommission the commander has started, from <c>CarrierStats.PendingDecommission</c> or <c>CarrierDecommission</c>.</summary>
/// <param name="ScrapTime">When the carrier will be scrapped, if the event said.</param>
/// <param name="Refund">The credits the commander gets back, if the event said.</param>
public sealed record CarrierDecommissionInfo(DateTimeOffset? ScrapTime, long? Refund);

/// <summary>A buy or sell order on the commander's own carrier market, from <c>CarrierTradeOrder</c>.</summary>
/// <param name="Key">Canonical commodity key (see <see cref="Colonisation.CommodityName"/>).</param>
/// <param name="Name">The commodity's display name (<c>Commodity_Localised</c> when the game gave one).</param>
/// <param name="Units">Tons wanted (purchase) or offered (sale) when the order was set.</param>
/// <param name="Price">Price per ton the order was set at, or null when not reported.</param>
/// <param name="IsPurchase">True for a buy order, false for a sale order.</param>
/// <param name="BlackMarket">Whether the order is on the carrier's secure warehouse market.</param>
public sealed record CarrierOrder(string Key, string Name, int Units, long? Price, bool IsPurchase, bool BlackMarket);
