using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using SignalThread.Internal;

namespace SignalThread.Elite.Spansh;

// Region listing for survey planning: one page of systems/search, either every system within a radius of a
// reference system (sorted nearest first) or every system whose name matches a wildcard pattern (sorted by
// name; used for boxel surveys, where the boxel is a name prefix). Checked against the live API on
// 2026-12-11:
//   - a sphere is the "distance" filter ({ "min": "0", "max": "<ly>" }) plus a top-level "reference_system";
//     each row then carries "distance" from it, and the reply carries a "reference" object with the
//     reference system's own "name" and "x"/"y"/"z";
//   - a name filter whose value is a single string with a trailing "*" is a prefix match
//     ("Synuefe XR-H d11-*" lists that boxel's 120 systems); without the "*" it is a fuzzy match, so it is
//     always sent with one;
//   - "size" above 500 is silently replaced by the default 25, so pages are capped at 500;
//   - only the first 10,000 results can be paged through (HTTP 400 beyond that), and "count" stops at 10,000;
//   - an unknown reference system is HTTP 400 "Invalid request".
// Rows have "id64", "name", "x", "y", "z" and "body_count" (null when nobody honked). A row without an id64,
// name or all three coordinates is skipped rather than failing the page.
public sealed partial class SpanshClient
{
    /// <summary>The most systems one <see cref="SearchRegionPageAsync"/> call returns (Spansh's own page limit).</summary>
    public const int MaxRegionPageSize = 500;

    /// <summary>How many results Spansh lets a search page through in total.</summary>
    public const int MaxRegionResults = 10_000;

    /// <summary>
    /// One page of the systems within <paramref name="radiusLy"/> of <paramref name="referenceSystem"/>,
    /// nearest first. Never throws, except that it rethrows <see cref="OperationCanceledException"/> when
    /// <paramref name="ct"/> is cancelled.
    /// </summary>
    /// <param name="referenceSystem">The system at the centre of the sphere.</param>
    /// <param name="radiusLy">The sphere's radius, in light years.</param>
    /// <param name="page">Zero-based page number.</param>
    /// <param name="size">Systems per page, clamped to 1..<see cref="MaxRegionPageSize"/>.</param>
    /// <param name="ct">Cancels the call.</param>
    public Task<SpanshRegionPage> SearchSphereAsync(
        string referenceSystem, double radiusLy, int page, int size = MaxRegionPageSize, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(referenceSystem)) return Task.FromResult(SpanshRegionPage.Failure("reference system is required"));
        if (!double.IsFinite(radiusLy) || radiusLy <= 0) return Task.FromResult(SpanshRegionPage.Failure("radius must be > 0"));

        var request = new Dictionary<string, object>
        {
            ["filters"] = new Dictionary<string, object>
            {
                ["distance"] = new { min = "0", max = radiusLy.ToString("0.###", CultureInfo.InvariantCulture) },
            },
            ["sort"] = new object[] { new { distance = new { direction = "asc" } } },
            ["size"] = Math.Clamp(size, 1, MaxRegionPageSize),
            ["page"] = Math.Max(0, page),
            ["reference_system"] = referenceSystem.Trim(),
        };
        return SearchRegionPageAsync(request, ct);
    }

    /// <summary>
    /// One page of the systems whose name starts with <paramref name="namePrefix"/>, in name order (a
    /// trailing <c>*</c> is added for the prefix match). Never throws, except that it rethrows
    /// <see cref="OperationCanceledException"/> when <paramref name="ct"/> is cancelled.
    /// </summary>
    /// <param name="namePrefix">What the name starts with.</param>
    /// <param name="page">Zero-based page number.</param>
    /// <param name="size">Systems per page, clamped to 1..<see cref="MaxRegionPageSize"/>.</param>
    /// <param name="ct">Cancels the call.</param>
    public Task<SpanshRegionPage> SearchNamePrefixAsync(
        string namePrefix, int page, int size = MaxRegionPageSize, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(namePrefix)) return Task.FromResult(SpanshRegionPage.Failure("name prefix is required"));

        var request = new Dictionary<string, object>
        {
            ["filters"] = new Dictionary<string, object>
            {
                ["name"] = new { value = namePrefix.TrimStart() + "*" },
            },
            ["sort"] = new object[] { new { name = new { direction = "asc" } } },
            ["size"] = Math.Clamp(size, 1, MaxRegionPageSize),
            ["page"] = Math.Max(0, page),
        };
        return SearchRegionPageAsync(request, ct);
    }

    /// <summary>Shared POST + parse for both region searches.</summary>
    private async Task<SpanshRegionPage> SearchRegionPageAsync(Dictionary<string, object> request, CancellationToken ct)
    {
        string body;
        try
        {
            using var response = await SendWithRetryAsync(
                c => _http.PostAsJsonAsync($"{_options.BaseUrl.TrimEnd('/')}/systems/search", request, Json, c), ct).ConfigureAwait(false);
            body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                if (DescribeRegionError(body) is { } why) return SpanshRegionPage.Failure($"HTTP {(int)response.StatusCode}: {why}");
                LibraryFaults.ReportStatus("Spansh: region search", response.StatusCode);
                return SpanshRegionPage.Failure($"HTTP {(int)response.StatusCode}");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { LibraryFaults.Report("Spansh: region search", ex); return SpanshRegionPage.Failure(ex.Message); }

        return ParseRegionPage(body);
    }

    /// <summary>Parse one region page.</summary>
    private static SpanshRegionPage ParseRegionPage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var rows = Results(root, out var recognised);
            if (!recognised)
            {
                LibraryFaults.ReportBadData("Spansh: region search", "unrecognised response shape");
                return SpanshRegionPage.Failure("unrecognised response shape");
            }

            var systems = new List<SpanshRegionSystem>(rows.Count);
            foreach (var r in rows)
            {
                if (!r.TryGetProperty("id64", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out var id64)) continue;
                if (ReadString(r, "name") is not { Length: > 0 } name) continue;
                if (ReadNullableDouble(r, "x") is not { } x || ReadNullableDouble(r, "y") is not { } y || ReadNullableDouble(r, "z") is not { } z) continue;
                int? bodyCount = r.TryGetProperty("body_count", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n) ? n : null;
                systems.Add(new SpanshRegionSystem(id64, name, x, y, z, ReadNullableDouble(r, "distance"), bodyCount));
            }

            int? total = root.TryGetProperty("count", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var t) ? t : null;
            SpanshRegionSystem? reference = null;
            if (root.TryGetProperty("reference", out var refEl) && refEl.ValueKind == JsonValueKind.Object &&
                ReadString(refEl, "name") is { Length: > 0 } refName &&
                ReadNullableDouble(refEl, "x") is { } rx && ReadNullableDouble(refEl, "y") is { } ry && ReadNullableDouble(refEl, "z") is { } rz)
            {
                var refId = refEl.TryGetProperty("id64", out var ri) && ri.ValueKind == JsonValueKind.Number && ri.TryGetInt64(out var rid) ? rid : 0;
                reference = new SpanshRegionSystem(refId, refName, rx, ry, rz, 0, null);
            }

            return SpanshRegionPage.Ok(systems, total, reference);
        }
        catch (JsonException ex) { LibraryFaults.Report("Spansh: region search", ex); return SpanshRegionPage.Failure("unparseable response: " + ex.Message); }
    }

    /// <summary>The "error" text of a failed search, bounded, or null when the body has none.</summary>
    private static string? DescribeRegionError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && ReadString(doc.RootElement, "error") is { Length: > 0 } error)
                return error.Length > 200 ? error[..200] : error;
        }
        catch (JsonException) { }
        return null;
    }
}

/// <summary>One system in a region listing, with its galactic position.</summary>
/// <param name="SystemAddress">The journal's SystemAddress (Spansh's id64).</param>
/// <param name="Name">The system name.</param>
/// <param name="X">Galactic X in light years from Sol.</param>
/// <param name="Y">Galactic Y in light years from Sol.</param>
/// <param name="Z">Galactic Z in light years from Sol.</param>
/// <param name="DistanceLy">Distance from the sphere's reference system; null for name searches.</param>
/// <param name="BodyCount">Bodies in the system per someone's FSS honk; null when nobody reported one.</param>
public sealed record SpanshRegionSystem(long SystemAddress, string Name, double X, double Y, double Z, double? DistanceLy, int? BodyCount);

/// <summary>One page of a region search; failures never throw.</summary>
public sealed class SpanshRegionPage
{
    /// <summary>True when the request succeeded and parsed.</summary>
    public bool IsOk { get; init; }

    /// <summary>What went wrong, when <see cref="IsOk"/> is false.</summary>
    public string? Error { get; init; }

    /// <summary>The systems on this page.</summary>
    public IReadOnlyList<SpanshRegionSystem> Systems { get; init; } = Array.Empty<SpanshRegionSystem>();

    /// <summary>How many systems match in all; Spansh stops counting at <see cref="SpanshClient.MaxRegionResults"/>.</summary>
    public int? Total { get; init; }

    /// <summary>The sphere's reference system with its position, when Spansh returned it.</summary>
    public SpanshRegionSystem? Reference { get; init; }

    /// <summary>A successful page.</summary>
    public static SpanshRegionPage Ok(IReadOnlyList<SpanshRegionSystem> systems, int? total, SpanshRegionSystem? reference)
        => new() { IsOk = true, Systems = systems, Total = total, Reference = reference };

    /// <summary>A failed page.</summary>
    public static SpanshRegionPage Failure(string message) => new() { IsOk = false, Error = message };
}
