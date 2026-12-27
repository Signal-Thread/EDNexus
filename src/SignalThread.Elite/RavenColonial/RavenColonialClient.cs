using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using SignalThread.Internal;

namespace SignalThread.Elite.RavenColonial;

/// <summary>
/// Queries the Raven Colonial read APIs (a project by id or by construction depot, the projects in a
/// system, and fleet carriers) and parses the replies into plain records. It can also report a commander's
/// delivery to a project (<see cref="ContributeAsync"/>) and a change to a carrier's cargo
/// (<see cref="PatchCarrierCargoAsync"/>). This is pure transport: matching a project
/// to what the commander is docked at, and deciding what to show or send, belongs to the caller.
/// Following the EDSM, Spansh and Galnet clients' convention it never throws for network/HTTP
/// problems; failures surface as <see cref="RavenResult{T}.Failure"/>, and an unknown project as an
/// OK result with a null value. A single instance is safe to reuse across queries.
/// </summary>
/// <remarks>
/// Every read here is public, so the client itself holds no credentials; only
/// <see cref="PatchCarrierCargoAsync"/> needs the commander's API key, passed on each call. The API's
/// numeric fields are declared as integer-or-string in the published schema, so every number is read
/// leniently rather than assuming a JSON number.
/// <para>
/// <see cref="ContributeAsync"/> is a write, yet it is unauthenticated too: the commander is only a path
/// segment, so anyone can post a delivery in anyone's name. That is Raven Colonial's design, not
/// something this client can mitigate, which is why callers must only send a commander's own
/// deliveries, and only when the commander has opted in.
/// </para>
/// </remarks>
public sealed class RavenColonialClient : IDisposable
{
    private readonly RavenColonialClientOptions _options;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    /// <summary>Creates the client.</summary>
    /// <param name="options">The calling application's identity and the client's settings.</param>
    /// <param name="http">Your own <see cref="HttpClient"/>, which stays yours to dispose; null to let this one create and own it.</param>
    public RavenColonialClient(RavenColonialClientOptions options, HttpClient? http = null)
    {
        _options = options;
        _ownsHttp = http is null;
        _http = http ?? new HttpClient();
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
            _http.DefaultRequestHeaders.UserAgent.Add(
                new ProductInfoHeaderValue(Sanitize(_options.SoftwareName), Sanitize(_options.SoftwareVersion)));
    }

    /// <summary>
    /// The shared state of one project. An OK result with a null value means Raven Colonial has no
    /// project with that id.
    /// </summary>
    public async Task<RavenResult<RavenProject>> GetProjectAsync(string buildId, CancellationToken ct = default)
    {
        if (!IsSafeSegment(buildId)) return RavenResult<RavenProject>.Ok(null);

        return await GetAsync($"{Base}/api/project/{Uri.EscapeDataString(buildId.Trim())}", ct, body =>
        {
            using var doc = JsonDocument.Parse(body);
            return RavenResult<RavenProject>.Ok(ReadProject(doc.RootElement));
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// The project registered against a construction depot — the match a docked commander needs. An
    /// OK result with a null value means the depot is not tracked on Raven Colonial.
    /// </summary>
    public async Task<RavenResult<RavenProject>> GetProjectForDepotAsync(
        long systemAddress, long marketId, CancellationToken ct = default)
    {
        return await GetAsync($"{Base}/api/System/{systemAddress}/{marketId}", ct, body =>
        {
            using var doc = JsonDocument.Parse(body);
            return RavenResult<RavenProject>.Ok(ReadProject(doc.RootElement));
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Every project Raven Colonial knows in a system, by name or id64. An OK result with an empty
    /// list means the system has none.
    /// </summary>
    public async Task<RavenResult<IReadOnlyList<RavenProjectRef>>> GetSystemProjectsAsync(
        string systemNameOrId64, CancellationToken ct = default)
    {
        if (!IsSafeSegment(systemNameOrId64))
            return RavenResult<IReadOnlyList<RavenProjectRef>>.Ok(Array.Empty<RavenProjectRef>());

        var url = $"{Base}/api/System/{Uri.EscapeDataString(systemNameOrId64.Trim())}";
        return await GetAsync(url, ct, body =>
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return RavenResult<IReadOnlyList<RavenProjectRef>>.Ok(Array.Empty<RavenProjectRef>());

            var projects = new List<RavenProjectRef>();
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (ReadString(el, "buildId") is not { Length: > 0 } id) continue;
                projects.Add(new RavenProjectRef(
                    BuildId: id,
                    BuildName: ReadString(el, "buildName") ?? "",
                    BuildType: ReadString(el, "buildType") ?? "",
                    SystemName: ReadString(el, "systemName") ?? "",
                    SystemAddress: ReadLong(el, "systemAddress"),
                    MarketId: ReadLong(el, "marketId"),
                    Complete: ReadBool(el, "complete"),
                    Architect: ReadString(el, "architectName")));
            }

            return RavenResult<IReadOnlyList<RavenProjectRef>>.Ok(projects);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Reports a commander's own delivery to a project: <c>POST /api/project/{buildId}/contribute/{cmdr}</c>
    /// with a JSON object of commodity name to units delivered. Never throws; a rejected, failed or
    /// unreachable call is a <see cref="RavenResult{T}.Failure"/>.
    /// </summary>
    /// <param name="buildId">The project's <see cref="RavenProject.BuildId"/>.</param>
    /// <param name="cmdr">The commander the delivery is credited to. The endpoint takes it on trust.</param>
    /// <param name="deltas">
    /// Commodity name to units delivered. Names must be spelled the way the project's own
    /// <see cref="RavenProject.Remaining"/> keys are; this client does not guess. Blank names and
    /// amounts of zero or less are dropped, and when nothing is left no request is made.
    /// </param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>
    /// OK with a receipt of what was actually sent, or a failure. A blank or dot-segment
    /// <paramref name="buildId"/> or <paramref name="cmdr"/>, and an empty <paramref name="deltas"/>,
    /// fail without touching the network.
    /// </returns>
    public async Task<RavenResult<RavenContribution>> ContributeAsync(
        string buildId, string cmdr, IReadOnlyDictionary<string, int> deltas, CancellationToken ct = default)
    {
        if (!IsSafeSegment(buildId)) return RavenResult<RavenContribution>.Failure("invalid build id");
        if (!IsSafeSegment(cmdr)) return RavenResult<RavenContribution>.Failure("invalid commander name");

        var send = new Dictionary<string, int>(StringComparer.Ordinal);
        if (deltas is not null)
            foreach (var (name, units) in deltas)
            {
                if (string.IsNullOrWhiteSpace(name) || units <= 0) continue;
                var key = name.Trim();
                send[key] = send.TryGetValue(key, out var already) ? already + units : units;
            }
        if (send.Count == 0) return RavenResult<RavenContribution>.Failure("nothing to contribute");

        var url = $"{Base}/api/project/{Uri.EscapeDataString(buildId.Trim())}/contribute/{Uri.EscapeDataString(cmdr.Trim())}";
        var json = JsonSerializer.Serialize(send);

        try
        {
            // A fresh request per attempt: a request message (and its content) can only be sent once.
            using var response = await SendWithRetryAsync(
                token => _http.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json"), token), ct)
                .ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
                return RavenResult<RavenContribution>.Ok(new RavenContribution(buildId.Trim(), send));
            LibraryFaults.ReportStatus("Raven Colonial: contribute", response.StatusCode);
            return RavenResult<RavenContribution>.Failure($"HTTP {(int)response.StatusCode}", (int)response.StatusCode);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { LibraryFaults.Report("Raven Colonial: contribute", ex); return RavenResult<RavenContribution>.Failure(ex.Message); }   // incl. an HttpClient timeout
    }

    /// <summary>
    /// A fleet carrier as Raven Colonial holds it, with the cargo reported for it. An OK result with a
    /// null value means Raven does not know the carrier — the answer that tells a caller to leave it be.
    /// </summary>
    public async Task<RavenResult<RavenCarrier>> GetCarrierAsync(long marketId, CancellationToken ct = default)
    {
        if (marketId <= 0) return RavenResult<RavenCarrier>.Ok(null);

        return await GetAsync($"{Base}/api/fc/{marketId.ToString(CultureInfo.InvariantCulture)}", ct, body =>
        {
            using var doc = JsonDocument.Parse(body);
            return RavenResult<RavenCarrier>.Ok(ReadCarrier(doc.RootElement, marketId));
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// The fleet carriers registered to a commander on Raven Colonial — the ones linked to their account,
    /// with the cargo reported for each (<c>GET /api/cmdr/{cmdr}/fc/all</c>). An OK result with an empty
    /// list means the commander has none, or Raven does not know the commander.
    /// </summary>
    public async Task<RavenResult<IReadOnlyList<RavenCarrier>>> GetCommanderCarriersAsync(
        string cmdr, CancellationToken ct = default)
    {
        IReadOnlyList<RavenCarrier> none = Array.Empty<RavenCarrier>();
        if (!IsSafeSegment(cmdr)) return RavenResult<IReadOnlyList<RavenCarrier>>.Ok(none);

        var result = await GetAsync($"{Base}/api/cmdr/{Uri.EscapeDataString(cmdr.Trim())}/fc/all", ct, body =>
        {
            using var doc = JsonDocument.Parse(body);
            var carriers = new List<RavenCarrier>();
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
                foreach (var el in doc.RootElement.EnumerateArray())
                    if (ReadCarrier(el, 0) is { MarketId: > 0 } carrier)
                        carriers.Add(carrier);
            return RavenResult<IReadOnlyList<RavenCarrier>>.Ok(carriers);
        }).ConfigureAwait(false);

        // "No such commander" is an empty registry, not a missing value.
        return result.IsOk && result.Value is null ? RavenResult<IReadOnlyList<RavenCarrier>>.Ok(none) : result;
    }

    /// <summary>
    /// Reports a change to a carrier's cargo: <c>PATCH /api/fc/{marketId}/cargo</c> with a JSON object of
    /// commodity to <em>signed</em> tons (positive adds to the carrier, negative removes), authenticated
    /// with the commander's Raven Colonial API key in the <c>rcc-key</c> header. Never throws; a rejected,
    /// failed or unreachable call is a <see cref="RavenResult{T}.Failure"/>, with
    /// <see cref="RavenResult{T}.StatusCode"/> set when Raven answered (401/403 mean the key was refused).
    /// </summary>
    /// <param name="marketId">The carrier's market id.</param>
    /// <param name="apiKey">The commander's API key. Never logged, and scrubbed from any failure text.</param>
    /// <remarks>
    /// The key travels in a custom header, which .NET keeps when it follows a redirect to another host
    /// (it strips only <c>Authorization</c>). So the <see cref="HttpClient"/> given to this client for
    /// this call must not follow redirects (<c>AllowAutoRedirect = false</c>); a 3xx is then an ordinary
    /// failure. The app builds such a client for the carrier sharing. The address must be https.
    /// </remarks>
    /// <param name="deltas">
    /// Commodity to signed tons. Names are put into Raven's spelling (<see cref="RavenCommodityKey"/>),
    /// repeated names are added together, and commodities that net to zero are dropped; when nothing is
    /// left no request is made.
    /// </param>
    /// <param name="ct">Cancels the call.</param>
    public async Task<RavenResult<RavenCarrierCargoUpdate>> PatchCarrierCargoAsync(
        long marketId, string apiKey, IReadOnlyDictionary<string, int> deltas, CancellationToken ct = default)
    {
        if (marketId <= 0) return RavenResult<RavenCarrierCargoUpdate>.Failure("invalid carrier id");
        if (!IsSafeHeaderValue(apiKey)) return RavenResult<RavenCarrierCargoUpdate>.Failure("invalid API key");
        var key = apiKey.Trim();

        // The key rides in a header, so it must never travel in the clear.
        if (!Uri.TryCreate(Base, UriKind.Absolute, out var baseUri) || baseUri.Scheme != Uri.UriSchemeHttps)
            return RavenResult<RavenCarrierCargoUpdate>.Failure("carrier sharing needs an https base address");

        var send = new Dictionary<string, int>(StringComparer.Ordinal);
        if (deltas is not null)
            foreach (var (name, units) in deltas)
            {
                var commodity = RavenCommodityKey.Normalize(name);
                if (commodity.Length == 0) continue;
                send[commodity] = send.TryGetValue(commodity, out var already) ? already + units : units;
            }
        foreach (var commodity in send.Where(kv => kv.Value == 0).Select(kv => kv.Key).ToList())
            send.Remove(commodity);
        if (send.Count == 0) return RavenResult<RavenCarrierCargoUpdate>.Failure("nothing to send");

        var url = $"{Base}/api/fc/{marketId.ToString(CultureInfo.InvariantCulture)}/cargo";
        var json = JsonSerializer.Serialize(send);

        try
        {
            // A fresh request per attempt: a request message (and its content) can only be sent once.
            using var response = await SendWithRetryAsync(async token =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Patch, url)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
                request.Headers.TryAddWithoutValidation("rcc-key", key);
                return await _http.SendAsync(request, token).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                LibraryFaults.ReportStatus("Raven Colonial: carrier cargo", response.StatusCode);
                return RavenResult<RavenCarrierCargoUpdate>.Failure($"HTTP {(int)response.StatusCode}", (int)response.StatusCode);
            }

            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return RavenResult<RavenCarrierCargoUpdate>.Ok(new RavenCarrierCargoUpdate(send, ReadCargoReply(body)));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { LibraryFaults.Report("Raven Colonial: carrier cargo", ex, key); return RavenResult<RavenCarrierCargoUpdate>.Failure(ex.Message.Replace(key, "***")); }   // incl. an HttpClient timeout
    }

    private string Base => _options.BaseUrl.TrimEnd('/');

    /// <summary>Shared GET + parse plumbing: never throws, mapping every failure onto a Failure result.</summary>
    private async Task<RavenResult<T>> GetAsync<T>(string url, CancellationToken ct, Func<string, RavenResult<T>> parse)
        where T : class
    {
        try
        {
            using var response = await SendWithRetryAsync(token => _http.GetAsync(url, token), ct).ConfigureAwait(false);

            // "No project here" is an ordinary answer for a depot nobody is tracking, not a fault.
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NoContent)
                return RavenResult<T>.Ok(null);

            if (!response.IsSuccessStatusCode)
            {
                LibraryFaults.ReportStatus("Raven Colonial: query", response.StatusCode);
                return RavenResult<T>.Failure($"HTTP {(int)response.StatusCode}", (int)response.StatusCode);
            }

            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(body) ? RavenResult<T>.Ok(null) : parse(body);
        }
        catch (JsonException ex) { LibraryFaults.Report("Raven Colonial: query", ex); return RavenResult<T>.Failure("unparseable response: " + ex.Message); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { LibraryFaults.Report("Raven Colonial: query", ex); return RavenResult<T>.Failure(ex.Message); }   // incl. an HttpClient timeout
    }

    /// <summary>
    /// Sends a request (built afresh by <paramref name="send"/> for each attempt) with a single retry
    /// when the server says it is busy (429/503): waits the server's <c>Retry-After</c> (or
    /// <see cref="RavenColonialClientOptions.TransientRetryDelay"/>) if that is within
    /// <see cref="RavenColonialClientOptions.MaxRetryAfter"/>, and otherwise hands the busy response straight back.
    /// </summary>
    private async Task<HttpResponseMessage> SendWithRetryAsync(
        Func<CancellationToken, Task<HttpResponseMessage>> send, CancellationToken ct)
    {
        var response = await send(ct).ConfigureAwait(false);
        if (response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable))
            return response;

        var wait = ReadRetryAfter(response) ?? _options.TransientRetryDelay;
        if (wait > _options.MaxRetryAfter) return response;

        response.Dispose();
        if (wait > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(false);
        return await send(ct).ConfigureAwait(false);
    }

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header?.Delta is { } delta) return delta >= TimeSpan.Zero ? delta : null;
        if (header?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }
        return null;
    }

    /// <summary>
    /// A value is only usable as a URL path segment if it is non-blank and not a dot-segment:
    /// <c>Uri.EscapeDataString("..")</c> leaves <c>..</c> untouched, and the HTTP stack would then
    /// collapse it and address a different endpoint.
    /// </summary>
    private static bool IsSafeSegment(string value)
    {
        var trimmed = value?.Trim();
        return !string.IsNullOrEmpty(trimmed) && trimmed is not ("." or "..");
    }

    /// <summary>A header value must be printable ASCII with no spaces: anything else cannot be sent safely (or is not a key).</summary>
    private static bool IsSafeHeaderValue(string? value)
    {
        var trimmed = value?.Trim();
        return !string.IsNullOrEmpty(trimmed) && trimmed.All(c => c is > ' ' and <= '~');
    }

    private static RavenCarrier? ReadCarrier(JsonElement root, long requestedId)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;

        var id = ReadLong(root, "marketId");
        var name = ReadString(root, "name");
        // An empty object is how "nothing here" looks when a service answers 200 for everything.
        if (id is null && string.IsNullOrEmpty(name)) return null;

        return new RavenCarrier(
            MarketId: id ?? requestedId,
            Name: name ?? "",
            DisplayName: ReadString(root, "displayName"),
            Owner: ReadString(root, "owner"),
            SystemName: ReadString(root, "systemName"),
            Cargo: root.TryGetProperty("cargo", out var cargo) ? ReadCargoMap(cargo) : new Dictionary<string, int>());
    }

    /// <summary>The reply to a cargo write: a commodity map, or nothing usable (an empty body is still a successful write).</summary>
    private static IReadOnlyDictionary<string, int> ReadCargoReply(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return new Dictionary<string, int>();
        try
        {
            using var doc = JsonDocument.Parse(body);
            return ReadCargoMap(doc.RootElement);
        }
        catch (JsonException ex) { LibraryFaults.Report("Raven Colonial: carrier cargo reply", ex); return new Dictionary<string, int>(); }
    }

    /// <summary>Commodity to tons in Raven's spelling; entries that are not whole numbers, or are zero, are left out.</summary>
    private static Dictionary<string, int> ReadCargoMap(JsonElement map)
    {
        var cargo = new Dictionary<string, int>(StringComparer.Ordinal);
        if (map.ValueKind != JsonValueKind.Object) return cargo;
        foreach (var entry in map.EnumerateObject())
        {
            var commodity = RavenCommodityKey.Normalize(entry.Name);
            if (commodity.Length == 0 || AsInt(entry.Value) is not { } units || units == 0) continue;
            cargo[commodity] = cargo.TryGetValue(commodity, out var already) ? already + units : units;
        }
        return cargo;
    }

    private static RavenProject? ReadProject(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (ReadString(root, "buildId") is not { Length: > 0 } buildId) return null;

        var remaining = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("commodities", out var commodities) && commodities.ValueKind == JsonValueKind.Object)
            foreach (var entry in commodities.EnumerateObject())
                if (AsInt(entry.Value) is { } units)
                    remaining[entry.Name] = units;

        // "commanders" maps a commander to the commodities they have taken on; only the names matter here.
        var contributors = new List<string>();
        if (root.TryGetProperty("commanders", out var commanders) && commanders.ValueKind == JsonValueKind.Object)
            foreach (var entry in commanders.EnumerateObject())
                contributors.Add(entry.Name);

        return new RavenProject(
            BuildId: buildId,
            BuildName: ReadString(root, "buildName") ?? "",
            BuildType: ReadString(root, "buildType") ?? "",
            SystemName: ReadString(root, "systemName") ?? "",
            SystemAddress: ReadLong(root, "systemAddress"),
            MarketId: ReadLong(root, "marketId"),
            Remaining: remaining,
            SumRemaining: ReadInt(root, "sumNeed") ?? remaining.Values.Sum(),
            MaxNeed: ReadInt(root, "maxNeed") ?? 0,
            Complete: ReadBool(root, "complete"),
            Architect: ReadString(root, "architectName"),
            Contributors: contributors);
    }

    private static string? ReadString(JsonElement e, string prop)
        => e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool ReadBool(JsonElement e, string prop)
        => e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.True;

    private static int? ReadInt(JsonElement e, string prop)
        => e.TryGetProperty(prop, out var v) ? AsInt(v) : null;

    private static long? ReadLong(JsonElement e, string prop)
        => e.TryGetProperty(prop, out var v) ? AsLong(v) : null;

    /// <summary>The schema declares its numbers as integer-or-string, so accept either.</summary>
    private static int? AsInt(JsonElement v) => AsLong(v) is { } l && l is >= int.MinValue and <= int.MaxValue
        ? (int)l
        : null;

    private static long? AsLong(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Number when v.TryGetInt64(out var n) => n,
        JsonValueKind.String when long.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) => s,
        _ => null,
    };

    /// <summary>User-Agent product tokens can't contain whitespace or separators; collapse them.</summary>
    private static string Sanitize(string value)
    {
        var cleaned = new string(value.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '-').ToArray());
        return string.IsNullOrEmpty(cleaned) ? "app" : cleaned;
    }

    /// <summary>Disposes the <see cref="HttpClient"/> if this client created it.</summary>
    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}
