using System.Text;
using Nexus.Core.Telemetry;

namespace Nexus.Core.Radio;

/// <summary>
/// Reads the song a Shoutcast/Icecast station says is on air: its in-band ICY <c>StreamTitle</c>,
/// usually "Artist - Title".
/// </summary>
/// <remarks>
/// LibVLC 3 only surfaces ICY titles for plain-<c>http://</c> streams (its HTTPS module ignores them),
/// and most of the built-in stations are HTTPS. So instead of asking the player, the radio opens a short
/// side request to the same stream asking for metadata (<c>Icy-MetaData: 1</c>), reads up to the first
/// metadata block (the server sends it every <c>icy-metaint</c> bytes, typically 16 KB), and hangs up.
/// It contacts only the station the user is already streaming, and sends no identifying data.
/// </remarks>
public static class IcyStreamTitle
{
    /// <summary>Upper bound on <c>icy-metaint</c> we'll honour: past this, reading to the block isn't worth it.</summary>
    internal const int MaxMetaInterval = 256 * 1024;

    /// <summary>How many metadata blocks to look at before giving up on a title (some servers send empty ones).</summary>
    internal const int MaxBlocks = 2;

    /// <summary>
    /// Deadline for the whole read. <see cref="HttpClient.Timeout"/> stops at the headers when reading
    /// with <see cref="HttpCompletionOption.ResponseHeadersRead"/>, so a station that sends headers and
    /// then stalls would otherwise hold the request open.
    /// </summary>
    internal static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(15);

    /// <summary>User agent of the side request when the caller names no app.</summary>
    public const string DefaultUserAgent = "Nexus-Radio";

    // One client per user agent (in practice, one per app), reused across reads.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, HttpClient> Clients = new(StringComparer.Ordinal);

    /// <summary>The shared client that sends <paramref name="userAgent"/> (e.g. <c>EDNexus-Radio</c>).</summary>
    public static HttpClient ClientFor(string userAgent) => Clients.GetOrAdd(userAgent, CreateClient);

    private static HttpClient CreateClient(string userAgent)
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        return http;
    }

    /// <summary>
    /// Fetch the current title from <paramref name="streamUrl"/>. Returns "" when the station sends
    /// metadata but no title, and null when it can't tell (no ICY support, network failure, timeout).
    /// Never throws except for cancellation.
    /// </summary>
    public static async Task<string?> ReadAsync(
        Uri streamUrl, CancellationToken ct = default, HttpClient? http = null, TimeSpan? timeout = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout ?? ReadTimeout);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, streamUrl);
            req.Headers.TryAddWithoutValidation("Icy-MetaData", "1");
            using var resp = await (http ?? ClientFor(DefaultUserAgent))
                .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;

            if (!TryGetMetaInterval(resp, out var metaInt)) return null;
            await using var body = await resp.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            return await ReadFromStreamAsync(body, metaInt, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Failures.Report("Radio: stream title", ex);
            return null; // our deadline, DNS, TLS, reset… the title just stays as it was
        }
    }

    private static bool TryGetMetaInterval(HttpResponseMessage resp, out int metaInt)
    {
        metaInt = 0;
        var value = resp.Headers.TryGetValues("icy-metaint", out var v) ? v.FirstOrDefault()
            : resp.Content.Headers.TryGetValues("icy-metaint", out var cv) ? cv.FirstOrDefault()
            : null;
        return int.TryParse(value?.Trim(), out metaInt) && metaInt is > 0 and <= MaxMetaInterval;
    }

    /// <summary>
    /// Skip <paramref name="metaInt"/> audio bytes, then read a metadata block (one length byte × 16,
    /// then that many bytes) and pull its <c>StreamTitle</c>. Looks at up to <see cref="MaxBlocks"/>
    /// blocks, since a server may send an empty block until the title changes. A non-empty block with
    /// no <c>StreamTitle</c> gives "" (the station says nothing is titled); null if the stream ends.
    /// </summary>
    internal static async Task<string?> ReadFromStreamAsync(Stream body, int metaInt, CancellationToken ct)
    {
        var skip = new byte[Math.Min(metaInt, 16 * 1024)];
        for (var block = 0; block < MaxBlocks; block++)
        {
            for (var remaining = metaInt; remaining > 0;)
            {
                var n = await body.ReadAsync(skip.AsMemory(0, Math.Min(remaining, skip.Length)), ct).ConfigureAwait(false);
                if (n == 0) return null;
                remaining -= n;
            }

            var lengthByte = new byte[1];
            if (!await ReadExactAsync(body, lengthByte, ct).ConfigureAwait(false)) return null;
            if (lengthByte[0] == 0) continue; // nothing new in this block

            var meta = new byte[lengthByte[0] * 16];
            if (!await ReadExactAsync(body, meta, ct).ConfigureAwait(false)) return null;
            return ParseStreamTitle(Decode(meta)) ?? "";
        }

        return null;
    }

    private static async Task<bool> ReadExactAsync(Stream body, byte[] buffer, CancellationToken ct)
    {
        try
        {
            await body.ReadExactlyAsync(buffer, ct).ConfigureAwait(false);
            return true;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
    }

    /// <summary>
    /// Most stations send UTF-8; older ones send Latin-1. Bytes that aren't valid UTF-8 are read as
    /// Latin-1 rather than shown as replacement characters. Trailing NUL padding is dropped.
    /// </summary>
    internal static string Decode(byte[] meta)
    {
        var end = meta.Length;
        while (end > 0 && meta[end - 1] == 0) end--;
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(meta, 0, end);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(meta, 0, end);
        }
    }

    /// <summary>
    /// The value of <c>StreamTitle='…';</c> in an ICY metadata string, trimmed ("" when empty), or null
    /// when there is no StreamTitle field. The value ends at the last <c>';</c> before the next field,
    /// so a title that itself contains an apostrophe ("Don't Stop") survives.
    /// </summary>
    public static string? ParseStreamTitle(string metadata)
    {
        const string key = "StreamTitle='";
        var start = metadata.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return null;
        start += key.Length;

        // Fields look like Key='value'; — find where the next one starts, and end before its "';".
        var next = metadata.IndexOf("';Stream", start, StringComparison.OrdinalIgnoreCase);
        var end = next >= 0 ? next : metadata.LastIndexOf("';", StringComparison.Ordinal);
        if (end < start) end = metadata.LastIndexOf('\'');
        if (end < start) end = metadata.Length;

        return metadata[start..end].Trim();
    }
}
