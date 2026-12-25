using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using SignalThread.Internal;

namespace StarCitizen.Community.Internal;

/// <summary>
/// The one GET both clients use: per-request timeout, a body-size cap, a fixed anonymous User-Agent and
/// optional extra headers. Never throws for network/HTTP problems (they come back as a null body); only a
/// cancellation of the caller's own token propagates.
/// </summary>
internal static class CommunityHttp
{
    /// <summary>Result of one GET: the status code (0 when no response arrived) and the body when the call succeeded.</summary>
    internal readonly record struct Response(int Status, string? Body)
    {
        public bool Ok => Body is not null && Status is >= 200 and < 300;
    }

    public static async Task<Response> GetAsync(
        HttpClient http, Uri url, string userAgent, TimeSpan timeout, long maxBytes,
        IReadOnlyDictionary<string, string>? headers, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            if (headers is not null)
                foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                // "Not found" is an ordinary answer: the ship or commodity is simply not in the database.
                if (response.StatusCode != HttpStatusCode.NotFound) LibraryFaults.ReportStatus("Community data: request", response.StatusCode);
                return new Response(status, null);
            }
            if (response.Content.Headers.ContentLength is { } declared && declared > maxBytes) return TooLarge(status);

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(chunk, timeoutCts.Token).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > maxBytes) return TooLarge(status);
                buffer.Write(chunk, 0, read);
            }
            return new Response(status, Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { LibraryFaults.Report("Community data: request", ex); return new Response(0, null); }   // timeout, DNS, TLS, reset...: all "no data"
    }

    private static Response TooLarge(int status)
    {
        LibraryFaults.ReportBadData("Community data: request", "the answer was larger than the limit");
        return new Response(status, null);
    }

    public static bool IsNotFound(Response r) => r.Status == (int)HttpStatusCode.NotFound;

    /// <summary>Parse JSON leniently; null for anything that is not a JSON document.</summary>
    public static JsonDocument? TryParse(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try { return JsonDocument.Parse(body, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException ex) { LibraryFaults.Report("Community data: parse", ex); return null; }
    }
}

/// <summary>Defensive readers over <see cref="JsonElement"/>: wrong types and missing keys become null.</summary>
internal static class Json
{
    public static JsonElement? Prop(this JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;

    public static JsonElement? Path(this JsonElement e, params string[] names)
    {
        JsonElement? cur = e;
        foreach (var n in names)
        {
            if (cur is not { } c) return null;
            cur = c.Prop(n);
        }
        return cur;
    }

    /// <summary>A number, or a numeric string ("1234.5"); null otherwise.</summary>
    public static double? Num(this JsonElement? e)
    {
        if (e is not { } v) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d)) return d;
        if (v.ValueKind == JsonValueKind.String &&
            double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && double.IsFinite(s)) return s;
        return null;
    }

    public static int? Int(this JsonElement? e)
        => e.Num() is { } d && d >= int.MinValue && d <= int.MaxValue ? (int)Math.Round(d) : null;

    public static long? Long(this JsonElement? e)
        => e.Num() is { } d && d >= long.MinValue && d <= long.MaxValue ? (long)Math.Round(d) : null;

    /// <summary>A 0/1 or true/false flag; false when missing.</summary>
    public static bool Flag(this JsonElement? e)
        => e is { } v && (v.ValueKind == JsonValueKind.True || (v.ValueKind != JsonValueKind.False && e.Num() is { } d && d != 0));

    public static string? Str(this JsonElement? e)
    {
        if (e is not { } v) return null;
        var s = v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            _ => null,
        };
        return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }
}

/// <summary>A tiny thread-safe time-to-live cache. Only successful lookups are stored by the clients.</summary>
internal sealed class TtlCache<TValue>(TimeSpan ttl, TimeProvider clock)
{
    private readonly Dictionary<string, (DateTimeOffset Expires, TValue Value)> _items = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    public bool TryGet(string key, out TValue value)
    {
        lock (_gate)
        {
            if (_items.TryGetValue(key, out var hit) && hit.Expires > clock.GetUtcNow())
            {
                value = hit.Value;
                return true;
            }
            _items.Remove(key);
        }
        value = default!;
        return false;
    }

    public void Set(string key, TValue value)
    {
        if (ttl <= TimeSpan.Zero) return;
        lock (_gate)
        {
            // Keep the cache bounded: drop expired entries when it grows.
            if (_items.Count >= 512)
            {
                var now = clock.GetUtcNow();
                foreach (var k in _items.Where(kv => kv.Value.Expires <= now).Select(kv => kv.Key).ToList()) _items.Remove(k);
                if (_items.Count >= 512) _items.Clear();
            }
            _items[key] = (clock.GetUtcNow() + ttl, value);
        }
    }

    public void Clear()
    {
        lock (_gate) _items.Clear();
    }
}
