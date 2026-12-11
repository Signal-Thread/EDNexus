using EDNexus.Core.Ship;
using EDNexus.Core.State;

namespace EDNexus.Core.Trade;

/// <summary>
/// What the journal says about where a trade route would start and what the ship can carry: the docked
/// station (with its market id), the cargo rack size from the last <c>Loadout</c>, the credit balance, and
/// whether the ship needs a large pad. Each piece is null/zero when the journal hasn't shown it, so the UI
/// can pre-fill what it knows and ask for the rest.
/// </summary>
public sealed record TradeRouteStart(
    string? System,
    string? Station,
    long? MarketId,
    int CargoCapacity,
    long Capital,
    bool? NeedsLargePad)
{
    /// <summary>Read the starting point from live state. Only a docked commander has a starting station.</summary>
    public static TradeRouteStart FromState(CommanderState s)
    {
        var docked = s.Docked && !string.IsNullOrWhiteSpace(s.StationName);
        var rack = s.Fsd?.CargoCapacity ?? 0;
        var cargo = rack > 0 && double.IsFinite(rack) ? (int)Math.Min(int.MaxValue, Math.Round(rack)) : 0;
        return new TradeRouteStart(
            System: string.IsNullOrWhiteSpace(s.StarSystem) ? null : s.StarSystem,
            Station: docked ? s.StationName : null,
            MarketId: docked && s.MarketId is > 0 ? s.MarketId : null,
            CargoCapacity: cargo,
            Capital: Math.Max(0, s.Balance),
            NeedsLargePad: ShipCatalog.NeedsLargePad(s.Ship));
    }
}
