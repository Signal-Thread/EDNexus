using System.Net.Http.Json;
using System.Text.Json;
using SignalThread.Internal;

namespace SignalThread.Elite.Spansh;

// Batched system lookup for route lookahead: one POST to systems/search names up to a page of systems
// (by id64 or by exact name) and returns, for each one Spansh knows, how many bodies it has (body_count,
// from someone's FSS honk) and how many of them it has actually seen. A system Spansh does not know is
// simply absent from the results. Checked against the live API on 2026-12-05: the id64 and name filters
// take an array of values, names match exactly (case-sensitively), and each result carries "id64",
// "name", "body_count" (null when nobody honked) and a "bodies" array whose rows have a "type" of
// "Star" or "Planet". Missing or reshaped fields degrade to null/zero rather than failing the batch.
public sealed partial class SpanshClient
{
    /// <summary>The most systems one <see cref="SearchSystemsAsync"/> call asks about.</summary>
    public const int MaxSystemsPerSearch = 20;

    /// <summary>
    /// Look up several systems at once, by journal <c>SystemAddress</c> (id64) and/or by exact name.
    /// Systems Spansh does not know are absent from the result. Never throws, except that it rethrows
    /// <see cref="OperationCanceledException"/> when <paramref name="ct"/> is cancelled. At most
    /// <see cref="MaxSystemsPerSearch"/> of each kind are sent; the rest are ignored.
    /// </summary>
    public async Task<SpanshSystemSearchResult> SearchSystemsAsync(
        IReadOnlyCollection<long>? ids, IReadOnlyCollection<string>? names, CancellationToken ct = default)
    {
        var idList = (ids ?? Array.Empty<long>()).Distinct().Take(MaxSystemsPerSearch).ToArray();
        var nameList = (names ?? Array.Empty<string>())
            .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal).Take(MaxSystemsPerSearch).ToArray();
        if (idList.Length == 0 && nameList.Length == 0) return SpanshSystemSearchResult.Ok(Array.Empty<SpanshSystemSummary>());

        var results = new List<SpanshSystemSummary>();
        // Spansh ANDs filters, so ids and names are separate searches.
        if (idList.Length > 0)
        {
            var r = await SearchOnceAsync(new Dictionary<string, object> { ["id64"] = new { value = idList } }, idList.Length, ct).ConfigureAwait(false);
            if (!r.IsOk) return r;
            results.AddRange(r.Systems);
        }
        if (nameList.Length > 0)
        {
            var r = await SearchOnceAsync(new Dictionary<string, object> { ["name"] = new { value = nameList } }, nameList.Length, ct).ConfigureAwait(false);
            if (!r.IsOk) return r;
            results.AddRange(r.Systems);
        }
        return SpanshSystemSearchResult.Ok(results);
    }

    private async Task<SpanshSystemSearchResult> SearchOnceAsync(Dictionary<string, object> filters, int size, CancellationToken ct)
    {
        string body;
        try
        {
            var request = new { filters, size, page = 0 };
            using var response = await SendWithRetryAsync(
                c => _http.PostAsJsonAsync($"{_options.BaseUrl.TrimEnd('/')}/systems/search", request, Json, c), ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                LibraryFaults.ReportStatus("Spansh: system search", response.StatusCode);
                return SpanshSystemSearchResult.Failure($"HTTP {(int)response.StatusCode}");
            }
            body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { LibraryFaults.Report("Spansh: system search", ex); return SpanshSystemSearchResult.Failure(ex.Message); }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var rows = Results(doc.RootElement, out var recognised);
            if (!recognised) return SpanshSystemSearchResult.Failure("unrecognised response shape");

            var list = new List<SpanshSystemSummary>();
            foreach (var r in rows)
            {
                if (!r.TryGetProperty("id64", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out var id64))
                    continue;
                int? bodyCount = r.TryGetProperty("body_count", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n) ? n : null;
                var known = 0;
                if (r.TryGetProperty("bodies", out var bodies) && bodies.ValueKind == JsonValueKind.Array)
                    foreach (var b in bodies.EnumerateArray())
                        if (b.ValueKind == JsonValueKind.Object && ReadString(b, "type") is { } type &&
                            (type.Equals("Star", StringComparison.OrdinalIgnoreCase) || type.Equals("Planet", StringComparison.OrdinalIgnoreCase)))
                            known++;
                list.Add(new SpanshSystemSummary(id64, ReadString(r, "name") ?? "", bodyCount, known));
            }
            return SpanshSystemSearchResult.Ok(list);
        }
        catch (JsonException ex) { LibraryFaults.Report("Spansh: system search", ex); return SpanshSystemSearchResult.Failure("unparseable response: " + ex.Message); }
    }
}

/// <summary>What Spansh knows about one system, in brief.</summary>
/// <param name="SystemAddress">The journal's SystemAddress (Spansh's id64).</param>
/// <param name="Name">The system's name.</param>
/// <param name="BodyCount">Bodies in the system according to someone's FSS honk; null when nobody reported one.</param>
/// <param name="KnownBodies">Stars and planets Spansh has actually seen (barycentres excluded).</param>
public sealed record SpanshSystemSummary(long SystemAddress, string Name, int? BodyCount, int KnownBodies);

/// <summary>The result of <see cref="SpanshClient.SearchSystemsAsync"/>; failures never throw.</summary>
public sealed class SpanshSystemSearchResult
{
    /// <summary>True when the request reached Spansh and parsed cleanly.</summary>
    public bool IsOk { get; init; }
    /// <summary>Failure detail when <see cref="IsOk"/> is false; null on success.</summary>
    public string? Error { get; init; }

    /// <summary>The systems Spansh knows; any asked about but absent are unknown to it.</summary>
    public IReadOnlyList<SpanshSystemSummary> Systems { get; init; } = Array.Empty<SpanshSystemSummary>();

    /// <summary>A successful result.</summary>
    public static SpanshSystemSearchResult Ok(IReadOnlyList<SpanshSystemSummary> systems) => new() { IsOk = true, Systems = systems };
    /// <summary>A failed result.</summary>
    public static SpanshSystemSearchResult Failure(string message) => new() { IsOk = false, Error = message };
}
