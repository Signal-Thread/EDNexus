using System.Globalization;
using System.Text.Json;
using SignalThread.Elite.Spansh;

namespace EDNexus.Core.Trade;

/// <summary>
/// The engine-side <see cref="ITradeRouter"/> adapter over Spansh's trade router. Maps the request to the
/// Spansh form and the legs back to engine types, and caches plotted routes on disk (briefly: prices move)
/// so replotting the same request skips the slow job round-trip.
/// </summary>
public sealed class SpanshTradeRouter : ITradeRouter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly SpanshClient _client;
    private readonly IResponseCache? _cache;

    public string SourceName => "Spansh";

    public SpanshTradeRouter(SpanshClient client, IResponseCache? cache = null)
    {
        _client = client;
        _cache = cache;
    }

    public async Task<TradeRouteResult> PlotAsync(TradeRouteRequest request, CancellationToken ct = default)
    {
        var key = CacheKey(request);
        if (_cache.GetTyped<TradeRoutePlan>(key, Json) is { Legs.Count: > 0 } cached)
            return TradeRouteResult.Ok(cached);

        var result = await _client.PlotTradeRouteAsync(new SpanshTradeRouteQuery
        {
            StartingMarketId = request.MarketId is > 0 ? request.MarketId : null,
            System = request.System,
            Station = request.Station,
            StartingCapital = request.Capital,
            MaxCargo = request.CargoCapacity,
            MaxHops = request.MaxHops,
            MaxHopDistanceLy = request.MaxHopDistanceLy,
            MaxStationDistanceLs = request.MaxStationDistanceLs,
            MaxPriceAge = request.MaxPriceAge,
            RequiresLargePad = request.RequiresLargePad,
            AllowPlanetary = request.AllowPlanetary,
            AllowPlayerOwned = request.AllowPlayerOwned,
            Unique = request.Unique,
        }, ct).ConfigureAwait(false);

        if (!result.IsOk) return TradeRouteResult.Failure(result.Error ?? "unknown error");

        var plan = new TradeRoutePlan(result.Legs.Select(ToLeg).ToList());
        // An empty plan (no profitable trade) is not cached: the next attempt may find fresher prices.
        if (plan.Legs.Count > 0) _cache?.Put(key, JsonSerializer.Serialize(plan, Json));
        return TradeRouteResult.Ok(plan);
    }

    private static TradeRouteLeg ToLeg(SpanshTradeLeg l) => new(
        ToStop(l.Source), ToStop(l.Destination), l.DistanceLy,
        l.Commodities.Select(c => new TradeRouteCargo(c.Name, c.Amount, c.BuyPrice, c.SellPrice, c.ProfitPerTon, c.TotalProfit)).ToList(),
        l.TotalProfit, l.CumulativeProfit);

    private static TradeRouteStop ToStop(SpanshTradeStop s) => new(s.System, s.Station, s.DistanceToArrivalLs, s.MarketUpdated);

    /// <summary>Every input that changes the answer, so different ships, wallets and filters never share an entry.</summary>
    private static string CacheKey(TradeRouteRequest r)
    {
        static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        static string B(bool v) => v ? "1" : "0";
        var start = r.MarketId is > 0
            ? "m:" + r.MarketId.Value.ToString(CultureInfo.InvariantCulture)
            : "s:" + r.System.Trim().ToLowerInvariant() + "/" + r.Station.Trim().ToLowerInvariant();
        return "spansh|traderoute|" + string.Join("|",
            start, r.CargoCapacity.ToString(CultureInfo.InvariantCulture), r.Capital.ToString(CultureInfo.InvariantCulture),
            r.MaxHops.ToString(CultureInfo.InvariantCulture), N(r.MaxHopDistanceLy),
            r.MaxStationDistanceLs.ToString(CultureInfo.InvariantCulture), N(r.MaxPriceAge.TotalHours),
            B(r.RequiresLargePad), B(r.AllowPlanetary), B(r.AllowPlayerOwned), B(r.Unique));
    }
}
