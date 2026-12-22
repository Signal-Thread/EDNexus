using System.Text.Json;
using EDNexus.Core.Trade;
using SignalThread.Elite.Spansh;

namespace EDNexus.Core.Exploration;

/// <summary>
/// <see cref="ISystemBodySource"/> over Spansh's per-system dump, which folds in EDSM and EDDN data.
/// Answers are cached on disk so revisiting a system (or restarting the app in it) skips the network.
/// </summary>
public sealed class SpanshSystemBodySource : ISystemBodySource
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly SpanshClient _client;
    private readonly IResponseCache? _cache;

    public SpanshSystemBodySource(SpanshClient client, IResponseCache? cache = null)
    {
        _client = client;
        _cache = cache;
    }

    public string SourceName => "Spansh";

    /// <summary>The system's bodies, or null when Spansh does not know it.</summary>
    /// <exception cref="InvalidOperationException">The lookup failed (network, HTTP or parse error).</exception>
    public async Task<RemoteSystem?> GetAsync(long systemAddress, CancellationToken ct)
    {
        var key = "spansh|system-dump|" + systemAddress;
        if (_cache.GetTyped<RemoteSystem>(key, Json) is { } cached) return cached;

        var result = await _client.GetSystemDumpAsync(systemAddress, ct).ConfigureAwait(false);
        if (!result.IsOk) throw new InvalidOperationException("Spansh system lookup failed: " + result.Error);
        if (result.Value is null) return null;   // not cached: someone may report the system soon

        var system = Map(result.Value);
        _cache?.Put(key, JsonSerializer.Serialize(system, Json));
        return system;
    }

    private static RemoteSystem Map(SpanshSystemDump dump) => new(
        dump.BodyCount,
        // Spansh also lists barycentres; only stars and planets are bodies to scan.
        dump.Bodies.Where(b => b.Type.Equals("Star", StringComparison.OrdinalIgnoreCase) || b.Type.Equals("Planet", StringComparison.OrdinalIgnoreCase)).Select(b =>
        {
            var isStar = string.Equals(b.Type, "Star", StringComparison.OrdinalIgnoreCase);
            return new RemoteBody(
                b.BodyId,
                b.Name,
                isStar,
                isStar ? StarType(b.SubType, b.SpectralClass) : null,
                isStar ? null : b.SubType,
                b.DistanceToArrivalLs,
                b.EarthMasses,
                b.SolarMasses,
                b.TerraformingState,
                b.IsLandable,
                b.GravityG,
                b.SurfaceTemperatureK,
                b.AtmosphereType,
                b.VolcanismType,
                b.BiologicalSignals,
                b.Genuses);
        }).ToList());

    /// <summary>
    /// The journal's <c>StarType</c> for a Spansh star: the spectral class's letters ("G2" → "G",
    /// "DA4" → "DA"), or "N"/"H" for neutron stars and black holes, which Spansh names in the sub-type.
    /// </summary>
    private static string StarType(string? subType, string? spectralClass)
    {
        var sub = subType ?? "";
        if (sub.Contains("Neutron", StringComparison.OrdinalIgnoreCase)) return "N";
        if (sub.Contains("Black Hole", StringComparison.OrdinalIgnoreCase))
            return sub.Contains("Supermassive", StringComparison.OrdinalIgnoreCase) ? "SupermassiveBlackHole" : "H";
        var letters = new string((spectralClass ?? "").TakeWhile(char.IsLetter).ToArray());
        if (letters.Length > 0) return letters;
        return sub.Contains("White Dwarf", StringComparison.OrdinalIgnoreCase) ? "D" : sub.Split(' ').FirstOrDefault() ?? "";
    }
}
