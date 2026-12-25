using System.Net;
using System.Text.Json;
using SignalThread.Internal;

namespace SignalThread.Elite.Spansh;

// Per-system dump: every body Spansh knows in one system, keyed by the journal's SystemAddress (id64).
// Field names follow Spansh's published galaxy schema (docs.spansh.co.uk/galaxy.schema.json). They have
// NOT been checked against the live /dump endpoint (it was unreachable when this was written), so the
// parser degrades missing or reshaped fields to null/empty rather than failing the whole system.
public sealed partial class SpanshClient
{
    /// <summary>
    /// Fetch the bodies Spansh knows in a system. Never throws, except that it rethrows
    /// <see cref="OperationCanceledException"/> when <paramref name="ct"/> is cancelled. A 404 is an OK
    /// result with no value (Spansh does not know the system).
    /// </summary>
    public async Task<SpanshSystemDumpResult> GetSystemDumpAsync(long systemAddress, CancellationToken ct = default)
    {
        string body;
        try
        {
            using var response = await SendWithRetryAsync(
                c => _http.GetAsync($"{_options.BaseUrl.TrimEnd('/')}/dump/{systemAddress}", c), ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return SpanshSystemDumpResult.Ok(null);
            if (!response.IsSuccessStatusCode)
            {
                LibraryFaults.ReportStatus("Spansh: system dump", response.StatusCode);
                return SpanshSystemDumpResult.Failure($"HTTP {(int)response.StatusCode}");
            }
            body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { LibraryFaults.Report("Spansh: system dump", ex); return SpanshSystemDumpResult.Failure(ex.Message); }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("system", out var system) ||
                system.ValueKind != JsonValueKind.Object)
                return SpanshSystemDumpResult.Failure("unrecognised response shape");

            var bodies = new List<SpanshDumpBody>();
            if (system.TryGetProperty("bodies", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var b in arr.EnumerateArray())
                    if (b.ValueKind == JsonValueKind.Object)
                        bodies.Add(ParseDumpBody(b));

            return SpanshSystemDumpResult.Ok(new SpanshSystemDump(
                systemAddress,
                ReadString(system, "name") ?? "",
                system.TryGetProperty("bodyCount", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n) ? n : null,
                bodies));
        }
        catch (JsonException ex) { LibraryFaults.Report("Spansh: system dump", ex); return SpanshSystemDumpResult.Failure("unparseable response: " + ex.Message); }
    }

    private static SpanshDumpBody ParseDumpBody(JsonElement b)
    {
        int? bodyId = b.TryGetProperty("bodyId", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var i) ? i : null;

        var biological = 0;
        var genuses = new List<string>();
        if (b.TryGetProperty("signals", out var signals) && signals.ValueKind == JsonValueKind.Object)
        {
            if (signals.TryGetProperty("signals", out var counts) && counts.ValueKind == JsonValueKind.Object)
                foreach (var p in counts.EnumerateObject())
                    if (p.Name.Contains("Biological", StringComparison.OrdinalIgnoreCase) &&
                        p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt32(out var count))
                        biological = count;

            if (signals.TryGetProperty("genuses", out var g) && g.ValueKind == JsonValueKind.Array)
                foreach (var s in g.EnumerateArray())
                    if (s.ValueKind == JsonValueKind.String && s.GetString() is { Length: > 0 } symbol)
                        genuses.Add(symbol);
        }

        return new SpanshDumpBody(
            BodyId: bodyId,
            Name: ReadString(b, "name") ?? "Unknown",
            Type: ReadString(b, "type") ?? "",
            SubType: ReadString(b, "subType"),
            SpectralClass: ReadString(b, "spectralClass"),
            DistanceToArrivalLs: ReadNullableDouble(b, "distanceToArrival"),
            EarthMasses: ReadNullableDouble(b, "earthMasses"),
            SolarMasses: ReadNullableDouble(b, "solarMasses"),
            GravityG: ReadNullableDouble(b, "gravity"),
            SurfaceTemperatureK: ReadNullableDouble(b, "surfaceTemperature"),
            AtmosphereType: ReadString(b, "atmosphereType"),
            VolcanismType: ReadString(b, "volcanismType"),
            TerraformingState: ReadString(b, "terraformingState"),
            IsLandable: ReadBool(b, "isLandable"),
            BiologicalSignals: biological,
            Genuses: genuses);
    }
}
