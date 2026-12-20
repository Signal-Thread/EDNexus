using System.Text.Json;
using StarCitizen.Community.Internal;

namespace StarCitizen.Community.Wiki;

/// <summary>Settings for <see cref="ScWikiClient"/>. The defaults suit the public service.</summary>
public sealed record ScWikiClientOptions
{
    /// <summary>API root. Routes are appended as <c>api/vehicles/...</c>.</summary>
    public Uri BaseUrl { get; init; } = new("https://api.star-citizen.wiki/");

    /// <summary>
    /// Locale passed as <c>?locale=</c> so translatable fields (foci, size) come back as plain strings.
    /// The parser also copes with the all-locales object form.
    /// </summary>
    public string Locale { get; init; } = "en_EN";

    /// <summary>How long a found vehicle is kept in memory. Ship specs change only with game patches.</summary>
    public TimeSpan CacheDuration { get; init; } = TimeSpan.FromHours(24);

    /// <summary>Per-request timeout.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Largest response body accepted (a single vehicle with its ports is a few hundred KB).</summary>
    public long MaxResponseBytes { get; init; } = 16 * 1024 * 1024;

    /// <summary>User-Agent sent with every request. Deliberately carries no user or machine details.</summary>
    public string UserAgent { get; init; } = "EDNexus";

    /// <summary>Clock for the cache (tests substitute a fake one).</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}

/// <summary>
/// Looks up ship specs on the Star Citizen Wiki API (<c>api.star-citizen.wiki</c>, the "in-game vehicles"
/// routes). Never throws for network, HTTP or JSON problems: a lookup that fails returns null. Found
/// vehicles are cached in memory for <see cref="ScWikiClientOptions.CacheDuration"/>. One instance is safe
/// to share.
/// </summary>
/// <remarks>
/// Endpoint shapes are taken from the OpenAPI annotations in the StarCitizenWiki/API repository
/// (<c>app/Http/Controllers/Api/Game/VehicleController.php</c> and
/// <c>app/Http/Resources/Game/Vehicle/VehicleResource.php</c>, read December 2026):
/// <list type="bullet">
/// <item><c>GET /api/vehicles/{identifier}</c>: identifier is a name/slug, class name or UUID; responds
/// <c>{"data": {vehicle}}</c> or 404.</item>
/// <item><c>GET /api/vehicles?filter[query]=...</c>: partial match on name or class name; responds
/// <c>{"data": [vehicle, ...], "links": ..., "meta": ...}</c>.</item>
/// </list>
/// </remarks>
public sealed class ScWikiClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly ScWikiClientOptions _options;
    private readonly TtlCache<ScShipSpecs> _cache;

    /// <summary>Create a client. Pass an <paramref name="http"/> to share a connection pool (it is not disposed).</summary>
    public ScWikiClient(HttpClient? http = null, ScWikiClientOptions? options = null)
    {
        _options = options ?? new ScWikiClientOptions();
        _ownsHttp = http is null;
        _http = http ?? new HttpClient();
        _cache = new TtlCache<ScShipSpecs>(_options.CacheDuration, _options.TimeProvider);
    }

    /// <summary>
    /// Specs for a vehicle given its display name ("Cutlass Black"), slug ("cutlass-black") or game class name
    /// as the telemetry reports it ("DRAK_Cutlass_Black"). Tries the exact show route first, then falls back to
    /// a search (with the class name turned into a display-name guess when it looks like one). Null when
    /// nothing matched or the service could not be reached.
    /// </summary>
    /// <exception cref="OperationCanceledException">Only when <paramref name="ct"/> itself is cancelled.</exception>
    public async Task<ScShipSpecs?> GetVehicleAsync(string nameOrClass, CancellationToken ct = default)
    {
        var key = nameOrClass?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 200) return null;
        if (_cache.TryGet(key, out var cached)) return cached;

        var (specs, reachable) = await ShowAsync(key, ct).ConfigureAwait(false);
        // Only a definite "not found" is worth a search; a dead or throttling service is not asked three more times.
        if (specs is null && reachable)
            specs = await SearchAsync(key, key, ct).ConfigureAwait(false);
        if (specs is null && reachable && GuessDisplayName(key) is { } guess && !guess.Equals(key, StringComparison.OrdinalIgnoreCase))
            specs = await SearchAsync(guess, key, ct).ConfigureAwait(false);

        if (specs is not null) _cache.Set(key, specs);
        return specs;
    }

    /// <summary>Forget every cached vehicle.</summary>
    public void ClearCache() => _cache.Clear();

    /// <summary>The show route. <c>reachable</c> is false when no answer came back, or a 429/5xx did.</summary>
    private async Task<(ScShipSpecs? Specs, bool Reachable)> ShowAsync(string identifier, CancellationToken ct)
    {
        var url = new Uri(_options.BaseUrl, $"api/vehicles/{Uri.EscapeDataString(identifier)}?locale={Uri.EscapeDataString(_options.Locale)}");
        var response = await GetAsync(url, ct).ConfigureAwait(false);
        if (response.Ok) return (ParseVehicleResponse(response.Body!), true);
        return (null, response.Status is > 0 and < 500 and not 429);
    }

    private async Task<ScShipSpecs?> SearchAsync(string query, string original, CancellationToken ct)
    {
        var url = new Uri(_options.BaseUrl,
            $"api/vehicles?{Uri.EscapeDataString("filter[query]")}={Uri.EscapeDataString(query)}" +
            $"&{Uri.EscapeDataString("page[size]")}=20&locale={Uri.EscapeDataString(_options.Locale)}");
        var response = await GetAsync(url, ct).ConfigureAwait(false);
        if (!response.Ok) return null;
        var candidates = ParseVehicleList(response.Body!);
        return PickBest(candidates, original, query);
    }

    private Task<CommunityHttp.Response> GetAsync(Uri url, CancellationToken ct)
        => CommunityHttp.GetAsync(_http, url, _options.UserAgent, _options.Timeout, _options.MaxResponseBytes, null, ct);

    /// <summary>
    /// The best match among search results: an exact class-name match, then an exact display name, then a
    /// name that equals the guessed display name, then the shortest name containing the query (so "Cutlass"
    /// prefers "Cutlass Black" over "Cutlass Black Best In Show Edition"), else the first result.
    /// </summary>
    internal static ScShipSpecs? PickBest(IReadOnlyList<ScShipSpecs> candidates, string original, string query)
    {
        if (candidates.Count == 0) return null;
        var guess = GuessDisplayName(original);
        return candidates.FirstOrDefault(c => string.Equals(c.ClassName, original, StringComparison.OrdinalIgnoreCase))
               ?? candidates.FirstOrDefault(c => string.Equals(c.Name, original, StringComparison.OrdinalIgnoreCase))
               ?? candidates.FirstOrDefault(c => guess is not null && string.Equals(c.Name, guess, StringComparison.OrdinalIgnoreCase))
               ?? candidates.Where(c => c.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).OrderBy(c => c.Name.Length).FirstOrDefault()
               ?? candidates[0];
    }

    /// <summary>
    /// "DRAK_Cutlass_Black" → "Cutlass Black": drop the four-letter manufacturer prefix and turn underscores into
    /// spaces. Null when the input does not look like a game class name.
    /// </summary>
    internal static string? GuessDisplayName(string classOrName)
    {
        if (!classOrName.Contains('_')) return null;
        var parts = classOrName.Split('_', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;
        var skip = parts[0].Length <= 5 && parts[0].All(char.IsLetter) && parts[0].Any(char.IsUpper) ? 1 : 0;
        return string.Join(' ', parts.Skip(skip));
    }

    /// <summary>Parse a show response (<c>{"data": {...}}</c>, or a bare vehicle object). Null when it is not a vehicle.</summary>
    public static ScShipSpecs? ParseVehicleResponse(string json)
    {
        using var doc = CommunityHttp.TryParse(json);
        if (doc is null) return null;
        var root = doc.RootElement;
        var data = root.Prop("data") ?? root;
        if (data.ValueKind == JsonValueKind.Array) return data.GetArrayLength() > 0 ? ParseVehicle(data[0]) : null;
        return ParseVehicle(data);
    }

    /// <summary>Parse a list/search response (<c>{"data": [...]}</c>). Entries that are not vehicles are skipped.</summary>
    public static IReadOnlyList<ScShipSpecs> ParseVehicleList(string json)
    {
        using var doc = CommunityHttp.TryParse(json);
        if (doc is null) return [];
        var data = doc.RootElement.Prop("data") ?? doc.RootElement;
        if (data.ValueKind != JsonValueKind.Array) return ParseVehicle(data) is { } single ? [single] : [];
        var list = new List<ScShipSpecs>();
        foreach (var item in data.EnumerateArray())
            if (ParseVehicle(item) is { } v) list.Add(v);
        return list;
    }

    /// <summary>Map one vehicle object. Null when it carries no name at all.</summary>
    public static ScShipSpecs? ParseVehicle(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Object) return null;
        var name = v.Prop("name").Str() ?? v.Prop("shipmatrix_name").Str() ?? v.Prop("game_name").Str();
        if (name is null) return null;

        var manufacturer = v.Prop("manufacturer");
        string? manufacturerName = manufacturer is { ValueKind: JsonValueKind.String } ? manufacturer.Str() : manufacturer?.Prop("name").Str();

        return new ScShipSpecs(
            Name: name,
            ClassName: v.Prop("class_name").Str() ?? v.Prop("game_name").Str(),
            Manufacturer: manufacturerName,
            ManufacturerCode: manufacturer?.Prop("code").Str(),
            Career: v.Prop("career").Str(),
            Role: v.Prop("role").Str(),
            Focus: FirstFocus(v.Prop("foci")),
            SizeClass: v.Prop("size_class").Int(),
            Size: Translation(v.Prop("size")),
            CrewMin: v.Path("crew", "min").Int(),
            CrewMax: v.Path("crew", "max").Int(),
            CargoScu: v.Prop("cargo_capacity").Num(),
            ScmSpeed: v.Path("speed", "scm").Num(),
            MaxSpeed: v.Path("speed", "max").Num(),
            QuantumFuelCapacity: v.Path("quantum", "quantum_fuel_capacity").Num(),
            HydrogenFuelCapacity: v.Path("fuel", "capacity").Num(),
            ShieldHp: v.Path("shield", "hp").Num() ?? v.Prop("shield_hp").Num(),
            HullHp: v.Prop("health").Num(),
            PriceAuec: CheapestPurchase(v.Path("uex_prices", "purchase")),
            MsrpUsd: v.Prop("msrp").Num() is > 0 and var msrp ? msrp : null,
            PledgeUrl: AbsolutePledgeUrl(v.Prop("pledge_url").Str()),
            WebUrl: v.Prop("web_url").Str(),
            GameVersion: v.Prop("version").Str())
        {
            IrEmission = v.Path("emission", "ir").Num(),
            EmIdle = v.Path("emission", "em_idle").Num(),
            EmMax = v.Path("emission", "em_max").Num(),
            CrossSection = v.Prop("cross_section_max").Num() ?? MaxOf(v.Path("cross_section", "length").Num(),
                v.Path("cross_section", "width").Num(), v.Path("cross_section", "height").Num()),
            ArmorHp = v.Path("armor", "health").Num(),
            GunCount = v.Path("weapon_snapshot", "pilot_guns_count").Int(),
            MissileCount = v.Path("weapon_snapshot", "missile_count").Int() ?? v.Path("missiles", "count").Int(),
        };
    }

    private static double? MaxOf(params double?[] values)
    {
        double? best = null;
        foreach (var x in values)
            if (x is { } d && (best is null || d > best)) best = d;
        return best;
    }

    /// <summary>A translatable field: a plain string (with <c>?locale=</c>) or an object of locale → string.</summary>
    private static string? Translation(JsonElement? e)
    {
        if (e is not { } v) return null;
        if (v.ValueKind == JsonValueKind.String) return e.Str();
        if (v.ValueKind != JsonValueKind.Object) return null;
        if (v.Prop("en_EN").Str() is { } en) return en;
        foreach (var p in v.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.Value.GetString())) return p.Value.GetString()!.Trim();
        return null;
    }

    private static string? FirstFocus(JsonElement? foci)
    {
        if (foci is not { ValueKind: JsonValueKind.Array } arr) return null;
        foreach (var f in arr.EnumerateArray())
            if (Translation(f) is { } s) return s;
        return null;
    }

    private static double? CheapestPurchase(JsonElement? purchases)
    {
        if (purchases is not { ValueKind: JsonValueKind.Array } arr) return null;
        double? best = null;
        foreach (var p in arr.EnumerateArray())
            if (p.Prop("price_buy").Num() is > 0 and var price && (best is null || price < best)) best = price;
        return best;
    }

    /// <summary>The API documents an absolute RSI URL; a bare path (as the Ship-Matrix stores it) is made absolute.</summary>
    private static string? AbsolutePledgeUrl(string? url)
    {
        if (url is null) return null;
        if (url.StartsWith('/')) return "https://robertsspaceindustries.com" + url;
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? url : null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}
