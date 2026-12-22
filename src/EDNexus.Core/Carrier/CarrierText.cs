using System.Globalization;

namespace EDNexus.Core.Carrier;

/// <summary>
/// Every player-facing string of the fleet carrier feature (card, voice callouts, CLI summary) in one
/// place, so it can move to a resource file when EDNexus is translated. Sentences are whole composite
/// format strings with numbered placeholders, never pieced together, so a translation can reorder them.
/// The placeholders each format takes are listed in its comment.
/// </summary>
public static class CarrierText
{
    /// <summary>Format a string from this class with the current culture.</summary>
    public static string Format(string format, params object?[] args) => string.Format(CultureInfo.CurrentCulture, format, args);

    /// <summary>Two independent sentences shown on one line: {0} first, {1} second.</summary>
    public const string TwoParts = "{0} · {1}";

    // --- Card: headings, labels and buttons (no placeholders) ---

    /// <summary>Section heading.</summary>
    public const string HeadingFinance = "FINANCE";
    /// <summary>Section heading.</summary>
    public const string HeadingServices = "SERVICES";
    /// <summary>Section heading.</summary>
    public const string HeadingTritium = "TRITIUM";
    /// <summary>Section heading.</summary>
    public const string HeadingRoute = "CARRIER ROUTE";
    /// <summary>Section heading.</summary>
    public const string HeadingOrders = "ORDERS";
    /// <summary>Label over the next waypoint.</summary>
    public const string LabelNextWaypoint = "NEXT WAYPOINT";
    /// <summary>Label beside the low-balance threshold field.</summary>
    public const string LabelWarnUnderWeeks = "Warn under (weeks)";
    /// <summary>Button: copy the next waypoint.</summary>
    public const string ButtonCopy = "Copy";
    /// <summary>Tooltip of the copy button.</summary>
    public const string TipCopy = "Copy the next waypoint to paste into the carrier's galaxy map";
    /// <summary>Tooltip of the previous-waypoint button.</summary>
    public const string TipPrevious = "Previous waypoint";
    /// <summary>Tooltip of the next-waypoint button.</summary>
    public const string TipNext = "Next waypoint";
    /// <summary>Button: search markets for tritium.</summary>
    public const string ButtonFindTritium = "Find tritium";
    /// <summary>Tooltip of the find-tritium button.</summary>
    public const string TipFindTritium = "Search for the nearest markets selling tritium on the Trade card";

    // --- Voice callouts ---

    /// <summary>{0} destination system.</summary>
    public const string VoiceJumpLocked = "Carrier jump to {0} is locked in.";
    /// <summary>No placeholders.</summary>
    public const string VoiceCooldownOver = "Carrier cooldown over. Ready to jump.";
    /// <summary>{0} weeks of upkeep covered, one decimal.</summary>
    public const string VoiceLowBalance = "Carrier balance low: about {0:N1} weeks of upkeep left.";

    // --- Card: identity and movement ---

    /// <summary>{0} carrier name, {1} callsign.</summary>
    public const string NameAndCallsign = "{0} · {1}";
    /// <summary>{0} system.</summary>
    public const string Location = "In {0}";
    /// <summary>{0} the booked destination, whose departure time has passed without an arrival being logged.</summary>
    public const string LocationExpected = "In {0} (the booked jump has departed; its arrival is not logged yet)";
    /// <summary>No placeholders.</summary>
    public const string NoCarrier = "No fleet carrier seen yet";
    /// <summary>No placeholders.</summary>
    public const string LocationUnknown = "Location not reported yet";
    /// <summary>{0} destination, {1} departure (local time), {2} time left.</summary>
    public const string JumpBooked = "Jump booked to {0}, departs {1:HH:mm} (in {2})";
    /// <summary>{0} destination, {1} time left.</summary>
    public const string JumpLocked = "Locked in for {0}, departs in {1}";
    /// <summary>{0} destination.</summary>
    public const string JumpBookedNoTime = "Jump booked to {0}";
    /// <summary>{0} time left.</summary>
    public const string Cooldown = "Cooldown: {0} until the next jump can be booked";
    /// <summary>No placeholders.</summary>
    public const string ReadyToJump = "Ready to jump";
    /// <summary>{0} tritium reserve (t), {1} jump range (ly).</summary>
    public const string FuelAndRange = "Tritium {0:N0} t · range {1:N0} ly";
    /// <summary>{0} docking access name, {1} notorious-access text.</summary>
    public const string Docking = "Docking: {0} · {1}";
    /// <summary>No placeholders.</summary>
    public const string NotoriousAllowed = "notorious allowed";
    /// <summary>No placeholders.</summary>
    public const string NotoriousRefused = "notorious refused";

    // --- Card: finance ---

    /// <summary>{0} carrier balance (cr).</summary>
    public const string Balance = "{0:N0} cr";
    /// <summary>{0} reserve (cr), {1} reserve percent, {2} available (cr).</summary>
    public const string ReserveAndAvailable = "Reserve {0:N0} cr ({1:0}%) · available {2:N0} cr";
    /// <summary>{0} weekly upkeep (cr), {1} weeks covered.</summary>
    public const string Upkeep = "Upkeep ≈ {0:N0} cr/week · covers about {1:N1} weeks";
    /// <summary>{0} weekly upkeep (cr).</summary>
    public const string UpkeepNoBalance = "Upkeep ≈ {0:N0} cr/week";
    /// <summary>{0} per-jump maintenance (cr).</summary>
    public const string JumpMaintenance = "Plus {0:N0} cr maintenance per jump.";
    /// <summary>{0} comma-separated service names.</summary>
    public const string UncostedServices = "Not costed (no figure in the data file): {0}";
    /// <summary>{0} weeks covered, {1} threshold in weeks.</summary>
    public const string LowBalanceWarning = "Low balance: about {0:N1} weeks of upkeep left (warning under {1:0} weeks).";
    /// <summary>{0} scrap time (local), {1} refund (cr).</summary>
    public const string Decommissioning = "Decommission pending: scrapped {0:yyyy-MM-dd HH:mm}, refund {1:N0} cr.";
    /// <summary>No placeholders.</summary>
    public const string DecommissioningNoTime = "Decommission pending.";
    /// <summary>{0} service name, {1} tariff percent.</summary>
    public const string TaxRate = "{0} {1:0}%";
    /// <summary>No placeholders.</summary>
    public const string FinanceUnknown = "Open carrier management in game to read the carrier bank.";

    // --- Card: services ---

    /// <summary>No placeholders.</summary>
    public const string ServiceActive = "active";
    /// <summary>No placeholders.</summary>
    public const string ServicePaused = "suspended";
    /// <summary>No placeholders.</summary>
    public const string ServiceCore = "core";
    /// <summary>{0} weekly cost (cr).</summary>
    public const string ServiceCost = "{0:N0} cr/wk";
    /// <summary>No placeholders.</summary>
    public const string ServiceCostUnknown = "cost unknown";

    // --- Card: tritium ---

    /// <summary>{0} reserve, {1} carrier cargo, {2} ship cargo, {3} total (all t).</summary>
    public const string TritiumOnHand = "On hand {3:N0} t = reserve {0:N0} + carrier cargo {1:N0} + ship {2:N0}";
    /// <summary>{0} tritium the rest of the route needs (t).</summary>
    public const string TritiumNeeded = "Route still needs {0:N0} t";
    /// <summary>{0} shortfall (t).</summary>
    public const string TritiumShort = "Short by {0:N0} t";
    /// <summary>No placeholders.</summary>
    public const string TritiumCovered = "Enough tritium for the rest of the route";
    /// <summary>No placeholders.</summary>
    public const string TritiumNoRoute = "Plot a fleet-carrier route on the Route card to compare it with what you hold.";

    // --- Card: orders ---

    /// <summary>{0} units, {1} price (cr).</summary>
    public const string OrderLine = "{0:N0} t @ {1:N0} cr";
    /// <summary>{0} units.</summary>
    public const string OrderLineNoPrice = "{0:N0} t";
    /// <summary>{0} commodity, {1} order size (t), {2} tallied stock (t).</summary>
    public const string OversoldWarning = "{0}: selling {1:N0} t but the cargo tally holds {2:N0} t";
    /// <summary>No placeholders.</summary>
    public const string OrdersMayBeStale = "As set by you. Trades other commanders make at your carrier are not logged, so the remaining amounts may be lower.";
    /// <summary>No placeholders. Side label of a purchase order.</summary>
    public const string OrderBuy = "BUY";
    /// <summary>No placeholders. Side label of a sale order.</summary>
    public const string OrderSell = "SELL";
    /// <summary>No placeholders.</summary>
    public const string NoOrders = "No buy or sell orders seen.";

    // --- Card: route walk-through ---

    /// <summary>{0} next waypoint index (1-based), {1} waypoint count, {2} jumps left.</summary>
    public const string RouteProgress = "Waypoint {0} of {1} · {2} jumps left";
    /// <summary>No placeholders.</summary>
    public const string RouteDone = "Route complete.";
    /// <summary>No placeholders.</summary>
    public const string RouteNone = "No fleet-carrier route plotted.";
    /// <summary>{0} system.</summary>
    public const string Copied = "Copied “{0}”: paste it into the carrier's galaxy map.";
    /// <summary>{0} jumps, {1} maintenance (cr).</summary>
    public const string RouteMaintenance = "{0} jumps add about {1:N0} cr maintenance to upkeep.";

    /// <summary>A display name for a <c>CrewRole</c> symbol; the symbol itself for one this version does not know.</summary>
    public static string ServiceName(string role) => role.ToLowerInvariant() switch
    {
        "captain" => "Bridge crew",
        "commodities" => "Commodity market",
        "carrierfuel" => "Tritium depot",
        "refuel" => "Refuel",
        "repair" => "Repair",
        "rearm" => "Armoury",
        "voucherredemption" => "Redemption office",
        "shipyard" => "Shipyard",
        "outfitting" => "Outfitting",
        "blackmarket" => "Secure warehouse",
        "exploration" => "Universal Cartographics",
        "bartender" => "Concourse bar",
        "vistagenomics" => "Vista Genomics",
        "pioneersupplies" => "Pioneer Supplies",
        _ => role,
    };

    /// <summary>A display name for a <c>TaxRate_*</c> suffix.</summary>
    public static string TaxName(string id) => id.ToLowerInvariant() switch
    {
        "rearm" => "Armoury",
        "refuel" => "Refuel",
        "repair" => "Repair",
        "shipyard" => "Shipyard",
        "outfitting" => "Outfitting",
        "pioneersupplies" => "Pioneer Supplies",
        _ => id,
    };

    /// <summary>A display name for a <c>DockingAccess</c> value.</summary>
    public static string DockingAccessName(string access) => access.ToLowerInvariant() switch
    {
        "all" => "everyone",
        "none" => "owner only",
        "friends" => "friends",
        "squadron" => "squadron",
        "squadronfriends" => "squadron and friends",
        _ => access,
    };

    /// <summary>
    /// The location line: the carrier's last reported system, or the booked destination once its departure
    /// has passed without an arrival in the journal (the game was closed when it jumped).
    /// </summary>
    public static string LocationLine(State.CommanderState s, DateTimeOffset now)
    {
        if (s.CarrierPendingSystem is { Length: > 0 } pending && s.CarrierPendingDeparture is { } departs && departs <= now)
            return Format(LocationExpected, pending);
        return s.CarrierSystem is { Length: > 0 } system ? Format(Location, system) : LocationUnknown;
    }

    /// <summary>A countdown as m:ss, or h:mm:ss past an hour.</summary>
    public static string Countdown(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1
            ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }
}
