using System.Globalization;
using System.Text.Json;

namespace SignalThread.Elite.Spansh;

// Spansh's trade router (the "Trade Planner" on spansh.co.uk): POST trade/route, then poll results/{job}.
public sealed partial class SpanshClient
{
    /// <summary>
    /// Plot a multi-leg trade route from a station. Same job/poll lifecycle and no-throw contract as
    /// <see cref="PlotRouteAsync"/> (cancellation excepted: it rethrows <see cref="OperationCanceledException"/>).
    /// Invalid input (no start, non-positive cargo, capital, hops or hop distance) returns a failure without a
    /// network call. Spansh's own refusals (for example "Could not find station") come back as the error.
    /// </summary>
    public Task<SpanshTradeRouteResult> PlotTradeRouteAsync(SpanshTradeRouteQuery query, CancellationToken ct = default)
    {
        if (query is null) return Task.FromResult(SpanshTradeRouteResult.Failure("query is required"));
        var hasMarket = query.StartingMarketId is > 0;
        var hasNames = !string.IsNullOrWhiteSpace(query.System) && !string.IsNullOrWhiteSpace(query.Station);
        if (!hasMarket && !hasNames) return Task.FromResult(SpanshTradeRouteResult.Failure("a starting market id, or system and station, are required"));
        if (query.MaxCargo <= 0) return Task.FromResult(SpanshTradeRouteResult.Failure("cargo capacity must be > 0"));
        if (query.StartingCapital <= 0) return Task.FromResult(SpanshTradeRouteResult.Failure("starting capital must be > 0"));
        if (query.MaxHops <= 0) return Task.FromResult(SpanshTradeRouteResult.Failure("max hops must be > 0"));
        if (!IsPositiveFinite(query.MaxHopDistanceLy)) return Task.FromResult(SpanshTradeRouteResult.Failure("max hop distance must be > 0"));

        static string I(long v) => v.ToString(CultureInfo.InvariantCulture);
        static string B(bool v) => v ? "1" : "0";
        FormUrlEncodedContent BuildForm()
        {
            var form = new Dictionary<string, string>
            {
                ["max_hops"] = I(query.MaxHops),
                ["max_hop_distance"] = Num(query.MaxHopDistanceLy),
                ["starting_capital"] = I(query.StartingCapital),
                ["max_cargo"] = I(query.MaxCargo),
                ["max_system_distance"] = I(Math.Max(1, query.MaxStationDistanceLs)),
                ["max_price_age"] = I((long)Math.Max(1, query.MaxPriceAge.TotalSeconds)),
                ["requires_large_pad"] = B(query.RequiresLargePad),
                ["allow_planetary"] = B(query.AllowPlanetary),
                ["allow_player_owned"] = B(query.AllowPlayerOwned),
                ["allow_prohibited"] = B(query.AllowProhibited),
                ["permit"] = B(query.AllowPermit),
                ["unique"] = B(query.Unique),
            };
            if (hasMarket) form["starting_market_id"] = I(query.StartingMarketId!.Value);
            else
            {
                form["system"] = query.System!.Trim();
                form["station"] = query.Station!.Trim();
            }
            return new FormUrlEncodedContent(form);
        }

        return RunJobAsync(
            c => _http.PostAsync($"{_options.BaseUrl.TrimEnd('/')}/trade/route", BuildForm(), c),
            ParseTradePoll, SpanshTradeRouteResult.Failure, ct);
    }

    /// <summary>
    /// Parse a trade-router poll: <c>result</c> is an array of legs, each with <c>source</c>, <c>destination</c>,
    /// <c>commodities</c>, <c>distance</c>, <c>total_profit</c> and <c>cumulative_profit</c>. A present-but-empty
    /// array is a legitimately empty route; any other shape is not recognised.
    /// </summary>
    private static (bool Done, SpanshTradeRouteResult Result) ParseTradePoll(string body)
        => ParsePoll(body, SpanshTradeRouteResult.Failure, root =>
        {
            if (!root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array)
                return SpanshTradeRouteResult.Failure("unrecognised result shape");

            var legs = new List<SpanshTradeLeg>();
            foreach (var leg in result.EnumerateArray())
            {
                if (leg.ValueKind != JsonValueKind.Object) continue;
                if (ReadStop(leg, "source") is not { } source || ReadStop(leg, "destination") is not { } destination) continue;

                var commodities = new List<SpanshTradeCommodity>();
                if (leg.TryGetProperty("commodities", out var cs) && cs.ValueKind == JsonValueKind.Array)
                    foreach (var c in cs.EnumerateArray())
                    {
                        if (c.ValueKind != JsonValueKind.Object) continue;
                        var src = c.TryGetProperty("source_commodity", out var s) && s.ValueKind == JsonValueKind.Object ? s : default;
                        var dst = c.TryGetProperty("destination_commodity", out var d) && d.ValueKind == JsonValueKind.Object ? d : default;
                        commodities.Add(new SpanshTradeCommodity(
                            Name: ReadString(c, "name") ?? "Unknown",
                            Amount: ReadInt(c, "amount"),
                            BuyPrice: src.ValueKind == JsonValueKind.Object ? ReadInt(src, "buy_price") : 0,
                            SellPrice: dst.ValueKind == JsonValueKind.Object ? ReadInt(dst, "sell_price") : 0,
                            Supply: src.ValueKind == JsonValueKind.Object ? ReadInt(src, "supply") : 0,
                            Demand: dst.ValueKind == JsonValueKind.Object ? ReadInt(dst, "demand") : 0,
                            ProfitPerTon: ReadInt(c, "profit"),
                            TotalProfit: ReadLong(c, "total_profit")));
                    }

                legs.Add(new SpanshTradeLeg(
                    source, destination,
                    DistanceLy: ReadDouble(leg, "distance"),
                    Commodities: commodities,
                    TotalProfit: ReadLong(leg, "total_profit"),
                    CumulativeProfit: ReadLong(leg, "cumulative_profit")));
            }
            return SpanshTradeRouteResult.Ok(legs);
        });

    /// <summary>A leg end, or null when it is missing or names no system/station (such a leg is skipped).</summary>
    private static SpanshTradeStop? ReadStop(JsonElement leg, string prop)
    {
        if (!leg.TryGetProperty(prop, out var s) || s.ValueKind != JsonValueKind.Object) return null;
        var system = ReadString(s, "system");
        var station = ReadString(s, "station");
        if (string.IsNullOrWhiteSpace(system) || string.IsNullOrWhiteSpace(station)) return null;

        // market_updated_at is Unix seconds; anything outside a sane range is treated as unknown.
        DateTimeOffset? updated = null;
        var unix = ReadLong(s, "market_updated_at");
        if (unix > 0 && unix < 253_402_300_799) updated = DateTimeOffset.FromUnixTimeSeconds(unix);

        return new SpanshTradeStop(system, station, ReadLong(s, "market_id"), ReadDouble(s, "distance_to_arrival"), updated);
    }
}
