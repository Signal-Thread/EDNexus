using EDNexus.Core.Colonisation;

namespace EDNexus.Core.Carrier;

/// <summary>
/// Tritium on hand against what the plotted carrier route still needs. On hand is the fuel reserve plus
/// any tritium stored as carrier cargo plus any in the ship's hold — both can be donated to the reserve.
/// </summary>
/// <param name="Reserve">Tritium in the carrier's fuel reserve (t).</param>
/// <param name="CarrierCargo">Tritium stored in the carrier's cargo hold (t), from the cargo tally.</param>
/// <param name="ShipCargo">Tritium in the ship's cargo hold (t).</param>
/// <param name="Needed">Tritium the rest of the route burns (t), or null when no route with fuel figures is plotted.</param>
public sealed record CarrierTritiumPlan(double Reserve, int CarrierCargo, int ShipCargo, double? Needed)
{
    /// <summary>The canonical commodity key for tritium (see <see cref="CommodityName"/>).</summary>
    public const string TritiumKey = "tritium";

    /// <summary>Everything that could go into the reserve.</summary>
    public double OnHand => Reserve + CarrierCargo + ShipCargo;

    /// <summary>How much more is needed to finish the route; 0 when covered, null without a route.</summary>
    public double? Shortfall => Needed is { } need ? Math.Max(0, need - OnHand) : null;

    /// <summary>
    /// Build the plan from the live figures. <paramref name="carrierStock"/> is keyed by canonical commodity
    /// key; <paramref name="shipCargo"/> by whatever name the <c>Cargo</c> event used (canonicalised here).
    /// </summary>
    public static CarrierTritiumPlan From(
        double reserve,
        IReadOnlyDictionary<string, int>? carrierStock,
        IEnumerable<KeyValuePair<string, int>>? shipCargo,
        double? needed)
    {
        var stored = carrierStock is not null && carrierStock.TryGetValue(TritiumKey, out var c) ? Math.Max(0, c) : 0;
        var aboard = shipCargo?.Where(kv => CommodityName.Canonicalize(kv.Key) == TritiumKey).Sum(kv => Math.Max(0, kv.Value)) ?? 0;
        return new CarrierTritiumPlan(Math.Max(0, reserve), stored, aboard, needed);
    }
}
