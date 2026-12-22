using System.Globalization;
using System.Text;
using System.Text.Json;
using SignalThread.Elite.Journal;
using EDNexus.Core.RamTah;
using EDNexus.Core.Surface;

namespace EDNexus.Core.SiteSurveys;

/// <summary>
/// The pure rules behind site surveys: which journal approaches count, when two records are the same site,
/// and the limits every point obeys, whether recorded, loaded or imported.
/// </summary>
public static class SiteRules
{
    /// <summary>The furthest a point may be from the site's logged position. EDNexus's own limit, not a game value.</summary>
    public const double MaxDistanceMeters = 10_000;

    /// <summary>The most points one site holds.</summary>
    public const int MaxPoints = 500;

    /// <summary>The longest site, body, system or point name.</summary>
    public const int MaxNameLength = 80;

    /// <summary>The longest note on a point.</summary>
    public const int MaxPointNoteLength = 500;

    /// <summary>The longest note on a site.</summary>
    public const int MaxSiteNoteLength = 2_000;

    private static readonly SitePointKind[] GuardianPoints =
        [SitePointKind.Area, SitePointKind.Item, SitePointKind.Obelisk, SitePointKind.Hazard, SitePointKind.Other];

    private static readonly SitePointKind[] SettlementPoints =
        [SitePointKind.Console, SitePointKind.DataPort, SitePointKind.Supplies, SitePointKind.Area, SitePointKind.Hazard, SitePointKind.Other];

    // Every planetary port checked listed "rearm" and "outfitting", and no on-foot settlement listed any of
    // these. The evidence is in docs/SITE_SURVEYS.md.
    private static readonly string[] PortServices = ["rearm", "outfitting", "shipyard", "socialspace"];

    /// <summary>The point kinds offered at a kind of site.</summary>
    public static IReadOnlyList<SitePointKind> PointKinds(SiteKind kind) => kind switch
    {
        SiteKind.Guardian => GuardianPoints,
        SiteKind.Settlement => SettlementPoints,
        _ => [SitePointKind.Other],
    };

    /// <summary>
    /// What an <c>ApproachSettlement</c> event names. Ports and settlements share the event and it has no
    /// station type, so they are told apart by the services listed. Places without a <c>MarketID</c> (tourist
    /// beacons) and with a symbol for a name (Thargoid sites) are neither.
    /// </summary>
    public static ApproachKind KindOf(JournalEntry approach)
    {
        var name = approach.GetString("Name");
        if (RamTahTracker.IsGuardianSite(name, approach.GetString("Name_Localised"))) return ApproachKind.Guardian;
        if (string.IsNullOrWhiteSpace(name) || name.TrimStart().StartsWith('$') || approach.GetInt64("MarketID") is not > 0) return ApproachKind.Other;

        if (!approach.Raw.TryGetProperty("StationServices", out var listed) || listed.ValueKind != JsonValueKind.Array) return ApproachKind.Unclear;
        var services = listed.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.String).Select(s => s.GetString()).ToList();
        if (services.Count == 0) return ApproachKind.Unclear;
        return services.Any(s => PortServices.Contains(s, StringComparer.OrdinalIgnoreCase)) ? ApproachKind.Other : ApproachKind.Settlement;
    }

    /// <summary>
    /// A record for the site an <c>ApproachSettlement</c> names (without an id or points), or null when it is
    /// not a surveyable site or lacks a body or usable coordinates.
    /// </summary>
    public static SiteSurvey? FromApproach(JournalEntry e, string? currentSystem)
    {
        var approached = KindOf(e);
        if (approached == ApproachKind.Other) return null;
        var guardian = approached == ApproachKind.Guardian;
        if (e.GetString("BodyName") is not { } body || string.IsNullOrWhiteSpace(body)) return null;
        if (e.GetDouble("Latitude") is not double lat || e.GetDouble("Longitude") is not double lon || !IsCoordinate(lat, lon)) return null;
        if (e.GetLocalised("Name") is not { } name || string.IsNullOrWhiteSpace(name)) return null;

        return new SiteSurvey
        {
            Kind = guardian ? SiteKind.Guardian : SiteKind.Settlement,
            Name = Clean(name, MaxNameLength),
            Symbol = Clean(e.GetString("Name"), MaxNameLength),
            MarketId = guardian ? null : e.GetInt64("MarketID"),
            Economy = guardian || Clean(e.GetLocalised("StationEconomy"), MaxNameLength).Trim() is not { Length: > 0 } economy ? null : economy,
            System = e.GetString("StarSystem") ?? currentSystem,
            SystemAddress = e.GetInt64("SystemAddress"),
            Body = body,
            Latitude = lat,
            Longitude = lon,
            FirstVisited = e.Timestamp,
            LastVisited = e.Timestamp,
        };
    }

    /// <summary>
    /// Whether two records are the same place: same kind, body and name symbol (the symbol carries the site's
    /// index on the body, and does not change with the game's language), and the same system when both say.
    /// Settlements go by the game's own <c>MarketID</c> instead when both have one.
    /// </summary>
    public static bool IsSameSite(SiteSurvey a, SiteSurvey b)
    {
        if (a.Kind != b.Kind || !Same(a.Body, b.Body)) return false;
        if (a.SystemAddress is { } x && b.SystemAddress is { } y && x != y) return false;
        if (a.MarketId is { } m && b.MarketId is { } n) return m == n;
        return string.IsNullOrEmpty(a.Symbol) || string.IsNullOrEmpty(b.Symbol) ? Same(a.Name, b.Name) : Same(a.Symbol, b.Symbol);
    }

    /// <summary>
    /// A record brought up to date by a new approach: what the game says about the site wins over an older or
    /// imported record, and what was recorded stays.
    /// </summary>
    public static SiteSurvey Reopen(SiteSurvey known, SiteSurvey seen) => known with
    {
        Name = seen.Name,
        Symbol = seen.Symbol ?? known.Symbol,
        MarketId = seen.MarketId ?? known.MarketId,
        Economy = seen.Economy ?? known.Economy,
        System = seen.System ?? known.System,
        SystemAddress = seen.SystemAddress ?? known.SystemAddress,
        Latitude = seen.Latitude,
        Longitude = seen.Longitude,
        FirstVisited = known.FirstVisited ?? seen.FirstVisited,
        LastVisited = known.LastVisited is { } last && last > seen.LastVisited ? last : seen.LastVisited,
    };

    /// <summary>Whether a point can be recorded at <paramref name="position"/> for <paramref name="site"/>, and if not, why.</summary>
    public static SitePositionProblem Check(SiteSurvey site, SurfacePosition? position)
    {
        if (position is not { BodyName: { Length: > 0 } body }) return SitePositionProblem.NoPosition;
        if (!Same(body, site.Body)) return SitePositionProblem.OtherBody;
        if (IsTooFar(site, position.PlanetRadius ?? site.PlanetRadius, position.Latitude, position.Longitude)) return SitePositionProblem.TooFar;
        return site.Points.Count >= MaxPoints ? SitePositionProblem.Full : SitePositionProblem.None;
    }

    /// <summary>Whether a position is beyond <see cref="MaxDistanceMeters"/> from the site. False while no radius is known.</summary>
    public static bool IsTooFar(SiteSurvey site, double? planetRadius, double latitude, double longitude)
        => planetRadius is double r
           && GreatCircle.Distance(site.Latitude, site.Longitude, latitude, longitude, r) > MaxDistanceMeters;

    /// <summary>Whether these are finite, in-range planetary coordinates.</summary>
    public static bool IsCoordinate(double latitude, double longitude)
        => double.IsFinite(latitude) && double.IsFinite(longitude) && Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180;

    /// <summary>Whether this could be a planet's radius: 10 km to 200,000 km. Only guards against nonsense in a file.</summary>
    public static bool IsPlanetRadius(double metres) => metres is >= 10_000 and <= 200_000_000;

    /// <summary>
    /// Text safe to show and save: control and invisible formatting characters removed (line breaks kept
    /// when <paramref name="multiline"/>), cut to <paramref name="max"/>. Not trimmed, so it can be used while typing.
    /// </summary>
    public static string Clean(string? text, int max, bool multiline = false)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(Math.Min(text.Length, max));
        foreach (var c in text)
        {
            if (sb.Length >= max) break;
            if (c == '\n' && multiline) sb.Append(c);
            else if (c is '\n' or '\t') sb.Append(' ');
            else if (CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format
                         or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))
                sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>
    /// A usable copy of a record read from the settings folder, or null when it cannot be used. Unusable
    /// points are dropped; nothing is dropped for being over a limit, since the commander recorded it.
    /// </summary>
    public static SiteSurvey? Repair(SiteSurvey? s)
    {
        if (s is null || string.IsNullOrWhiteSpace(s.Id) || string.IsNullOrWhiteSpace(s.Name) || string.IsNullOrWhiteSpace(s.Body)) return null;
        if (!IsCoordinate(s.Latitude, s.Longitude)) return null;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        return s with
        {
            PlanetRadius = s.PlanetRadius is double r && IsPlanetRadius(r) ? r : null,
            Note = s.Note ?? "",
            Points = (s.Points ?? [])
                .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Id) && IsCoordinate(p.Latitude, p.Longitude) && ids.Add(p.Id))
                .Select(p => p with { Name = p.Name ?? "", Note = p.Note ?? "" })
                .ToList(),
        };
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
