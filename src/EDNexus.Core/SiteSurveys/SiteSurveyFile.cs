using System.Text.Json;
using System.Text.Json.Serialization;

namespace EDNexus.Core.SiteSurveys;

/// <summary>Why a survey file was refused. Nothing is changed when one is.</summary>
public enum SiteImportError
{
    /// <summary>Imported.</summary>
    None,

    /// <summary>Larger than <see cref="SiteSurveyFile.MaxBytes"/>.</summary>
    TooLarge,

    /// <summary>Not JSON, or not a site survey.</summary>
    NotASurvey,

    /// <summary>Written by a newer version in a format this one does not read.</summary>
    NewerVersion,

    /// <summary>A kind of site this version does not survey.</summary>
    UnknownSiteKind,

    /// <summary>The site itself is missing something or out of range.</summary>
    BadSite,

    /// <summary>More than <see cref="SiteRules.MaxPoints"/> points, in the file or once merged.</summary>
    TooManyPoints,

    /// <summary>A point is missing something, out of range or over a length limit.</summary>
    BadPoint,

    /// <summary>A point is further than <see cref="SiteRules.MaxDistanceMeters"/> from the site.</summary>
    PointTooFar,

    /// <summary>It has points but no planet radius, so their distance from the site cannot be checked.</summary>
    NoPlanetRadius,

    /// <summary>The commander already holds <see cref="SiteSurveyService.MaxSitesForImport"/> surveys.</summary>
    TooManySites,
}

/// <summary>The outcome of an import.</summary>
/// <param name="Error">Why it was refused, or <see cref="SiteImportError.None"/>.</param>
/// <param name="PointNumber">For a point error, which point in the file (from 1).</param>
/// <param name="SiteId">The survey the points went into.</param>
/// <param name="Added">Points added.</param>
/// <param name="Skipped">Points already held, left as they were.</param>
public sealed record SiteImportResult(SiteImportError Error, int PointNumber = 0, string? SiteId = null, int Added = 0, int Skipped = 0)
{
    /// <summary>True when the file was imported.</summary>
    public bool IsOk => Error == SiteImportError.None;
}

/// <summary>
/// The file commanders share: one site and its points, as versioned JSON. Reading treats the file as
/// untrusted: size, counts, text lengths and coordinates are all checked, and one bad entry refuses the
/// whole file rather than importing part of it. The format is described in <c>docs/SITE_SURVEYS.md</c>.
/// </summary>
public static class SiteSurveyFile
{
    /// <summary>The value of the file's <c>format</c> field.</summary>
    public const string Format = "ednexus-site-survey";

    /// <summary>The newest format version this build reads, and the one it writes.</summary>
    public const int Version = 1;

    /// <summary>The largest file read. A full survey with every text at its limit fits.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        MaxDepth = 8,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>The file contents for one survey. Carries no commander name and no visit dates.</summary>
    public static byte[] Write(SiteSurvey s) => JsonSerializer.SerializeToUtf8Bytes(new FileDto
    {
        Format = Format,
        Version = Version,
        Site = new SiteDto
        {
            Kind = s.Kind.ToString(),
            Name = s.Name,
            Symbol = s.Symbol,
            MarketId = s.MarketId,
            Economy = s.Economy,
            System = s.System,
            SystemAddress = s.SystemAddress,
            Body = s.Body,
            Latitude = s.Latitude,
            Longitude = s.Longitude,
            PlanetRadius = s.PlanetRadius,
            Note = s.Note,
        },
        Points = s.Points.Select(p => (PointDto?)new PointDto
        {
            Id = p.Id,
            Kind = p.Kind.ToString(),
            Name = p.Name,
            Note = p.Note,
            Latitude = p.Latitude,
            Longitude = p.Longitude,
            Recorded = p.Recorded,
        }).ToList(),
    }, Options);

    /// <summary>
    /// Read at most <see cref="MaxBytes"/> from <paramref name="stream"/>; null when there is more. The
    /// stream's own length is not trusted.
    /// </summary>
    public static async Task<byte[]?> ReadLimitedAsync(Stream stream, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81_920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxBytes) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>
    /// Check a file and turn it into a survey (without a local id or visit dates, every point marked
    /// imported). The survey is null when the result is an error.
    /// </summary>
    public static (SiteSurvey? Survey, SiteImportResult Result) Parse(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length > MaxBytes) return Fail(SiteImportError.TooLarge);
        if (utf8.StartsWith("\uFEFF"u8)) utf8 = utf8[3..];   // a text editor's byte-order mark

        FileDto? file;
        try
        {
            // The envelope first: a newer format may not fit the rest.
            var head = JsonSerializer.Deserialize<HeadDto>(utf8, Options);
            if (head?.Format != Format || head.Version is not int version || version < 1) return Fail(SiteImportError.NotASurvey);
            if (version > Version) return Fail(SiteImportError.NewerVersion);
            file = JsonSerializer.Deserialize<FileDto>(utf8, Options);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return Fail(SiteImportError.NotASurvey);
        }

        if (file?.Site is not { } s) return Fail(SiteImportError.BadSite);
        if (!TryKind<SiteKind>(s.Kind, out var siteKind)) return Fail(SiteImportError.UnknownSiteKind);
        if (Text(s.Name, SiteRules.MaxNameLength) is not { Length: > 0 } name
            || Text(s.Body, SiteRules.MaxNameLength) is not { Length: > 0 } body
            || Text(s.Symbol, SiteRules.MaxNameLength) is not { } symbol
            || Text(s.Economy, SiteRules.MaxNameLength) is not { } economy
            || s.MarketId is <= 0
            || Text(s.System, SiteRules.MaxNameLength) is not { } system
            || Text(s.Note, SiteRules.MaxSiteNoteLength, multiline: true) is not { } note
            || s.Latitude is not double lat || s.Longitude is not double lon || !SiteRules.IsCoordinate(lat, lon)
            || s.PlanetRadius is double r && !SiteRules.IsPlanetRadius(r))
            return Fail(SiteImportError.BadSite);

        var survey = new SiteSurvey
        {
            Kind = siteKind,
            Name = name,
            Symbol = symbol.Length > 0 ? symbol : null,
            MarketId = s.MarketId,
            Economy = economy.Length > 0 ? economy : null,
            System = system.Length > 0 ? system : null,
            SystemAddress = s.SystemAddress,
            Body = body,
            Latitude = lat,
            Longitude = lon,
            PlanetRadius = s.PlanetRadius,
            Note = note,
        };

        var entries = file.Points ?? [];
        if (entries.Count > SiteRules.MaxPoints) return Fail(SiteImportError.TooManyPoints);
        var points = new List<SitePoint>(entries.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i] is not { } p
                || !Guid.TryParseExact(p.Id, "N", out var id) || !ids.Add(id.ToString("N"))
                || Text(p.Name, SiteRules.MaxNameLength) is not { } pointName
                || Text(p.Note, SiteRules.MaxPointNoteLength) is not { } pointNote
                || p.Latitude is not double plat || p.Longitude is not double plon || !SiteRules.IsCoordinate(plat, plon))
                return Fail(SiteImportError.BadPoint, i + 1);
            if (survey.PlanetRadius is null) return Fail(SiteImportError.NoPlanetRadius);   // distances cannot be checked without it
            if (SiteRules.IsTooFar(survey, survey.PlanetRadius, plat, plon)) return Fail(SiteImportError.PointTooFar, i + 1);

            points.Add(new SitePoint
            {
                Id = id.ToString("N"),
                Kind = TryKind<SitePointKind>(p.Kind, out var kind) ? kind : SitePointKind.Other,
                Name = pointName,
                Note = pointNote,
                Latitude = plat,
                Longitude = plon,
                Recorded = p.Recorded,
                Imported = true,
            });
        }

        return (survey with { Points = points }, new SiteImportResult(SiteImportError.None));
    }

    private static (SiteSurvey?, SiteImportResult) Fail(SiteImportError error, int point = 0) => (null, new SiteImportResult(error, point));

    /// <summary>Cleaned, trimmed text ("" for none), or null when it is over the limit.</summary>
    private static string? Text(string? raw, int max, bool multiline = false)
        => raw is { } t && t.Length > max ? null : SiteRules.Clean(raw, max, multiline).Trim();

    /// <summary>Match an enum by its exact name only (Enum.TryParse would also take numbers and lists).</summary>
    private static bool TryKind<T>(string? text, out T kind) where T : struct, Enum
    {
        foreach (var value in Enum.GetValues<T>())
            if (value.ToString() == text) { kind = value; return true; }
        kind = default;
        return false;
    }

    private sealed class HeadDto
    {
        public string? Format { get; set; }
        public int? Version { get; set; }
    }

    private sealed class FileDto
    {
        public string? Format { get; set; }
        public int? Version { get; set; }
        public SiteDto? Site { get; set; }
        public List<PointDto?>? Points { get; set; }
    }

    private sealed class SiteDto
    {
        public string? Kind { get; set; }
        public string? Name { get; set; }
        public string? Symbol { get; set; }
        public long? MarketId { get; set; }
        public string? Economy { get; set; }
        public string? System { get; set; }
        public long? SystemAddress { get; set; }
        public string? Body { get; set; }
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
        public double? PlanetRadius { get; set; }
        public string? Note { get; set; }
    }

    private sealed class PointDto
    {
        public string? Id { get; set; }
        public string? Kind { get; set; }
        public string? Name { get; set; }
        public string? Note { get; set; }
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
        public DateTimeOffset? Recorded { get; set; }
    }
}
