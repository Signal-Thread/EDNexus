using System.Globalization;
using System.Text.Json;

namespace SignalThread.Elite.Inara;

/// <summary>Outcome category of an <see cref="InaraReadClient"/> call.</summary>
public enum InaraReadStatus
{
    /// <summary>Data was returned (fresh, cached, or stale-on-error). Check <see cref="InaraReadResult{T}.IsStale"/> and <see cref="InaraReadResult{T}.Age"/>.</summary>
    Ok,
    /// <summary>Inara answered but has no matching data.</summary>
    NotFound,
    /// <summary>The consent gate or a missing API key blocked the call; no request was made and no cached data is served.</summary>
    Disabled,
    /// <summary>Rate limited (by Inara or by our own local limiter) and nothing usable cached to serve.</summary>
    RateLimited,
    /// <summary>Bad API key or another non-retryable refusal.</summary>
    Rejected,
    /// <summary>Network, transport, size-limit, invalid input, or parse/shape failure and nothing usable cached to serve.</summary>
    Error,
    /// <summary>The caller cancelled the call (or the client was disposed).</summary>
    Cancelled,
}

/// <summary>Result of a read call. The client never throws; inspect <see cref="Status"/>.</summary>
/// <param name="Status">Outcome category.</param>
/// <param name="Value">The data when <see cref="Status"/> is <see cref="InaraReadStatus.Ok"/>.</param>
/// <param name="FromCache">True when served from the local cache (fresh or stale).</param>
/// <param name="IsStale">True when the cached value is past its TTL and was served because a refresh failed.</param>
/// <param name="Message">Short, sanitised, length-capped diagnostic. Never contains the API key.</param>
/// <param name="RetryAfter">How long until a live request will be allowed, when known.</param>
/// <param name="Age">How long ago the value was fetched (monotonic). Null when there is no value.</param>
/// <param name="FetchedAt">Wall-clock time the value was fetched, for "as of ..." display. Null when there is no value.</param>
public sealed record InaraReadResult<T>(
    InaraReadStatus Status, T? Value, bool FromCache = false, bool IsStale = false, string? Message = null,
    TimeSpan? RetryAfter = null, TimeSpan? Age = null, DateTimeOffset? FetchedAt = null)
{
    /// <summary>True when <see cref="Value"/> is usable (fresh, cached, or stale-on-error).</summary>
    public bool HasValue => Status == InaraReadStatus.Ok && Value is not null;
}

/// <summary>A commander's public Inara profile.</summary>
/// <param name="CommanderName">The in-game commander name. Null when the name asked for had no exact match: the profile may then be someone else's.</param>
/// <param name="InaraName">The Inara user name.</param>
/// <param name="InaraUrl">The profile's page on Inara.</param>
/// <param name="AvatarUrl">The profile's picture.</param>
/// <param name="GameRole">Their preferred role in the game.</param>
/// <param name="Allegiance">Their preferred superpower.</param>
/// <param name="Power">Their preferred Powerplay power.</param>
/// <param name="Squadron">Their squadron, or null.</param>
/// <param name="MainShip">The ship they marked as their main one, or null.</param>
/// <param name="Ranks">Their pilot ranks.</param>
/// <param name="OtherNamesFound">Similar names, when Inara had no exact match for the name asked for.</param>
/// <remarks>Members are null when Inara leaves them out, for example because the commander doesn't share them.</remarks>
public sealed record InaraCommanderProfile(
    string? CommanderName, string? InaraName, string? InaraUrl, string? AvatarUrl,
    string? GameRole, string? Allegiance, string? Power, InaraSquadron? Squadron, InaraMainShip? MainShip,
    IReadOnlyList<InaraRank> Ranks, IReadOnlyList<string> OtherNamesFound);

/// <summary>A pilot rank entry. <see cref="Progress"/> is 0..1 when supplied.</summary>
/// <param name="Name">The rank's name, e.g. the career it belongs to.</param>
/// <param name="Value">The rank reached, as a number.</param>
/// <param name="Progress">Progress to the next rank, 0..1, when supplied.</param>
public sealed record InaraRank(string Name, int? Value, double? Progress);

/// <summary>The squadron in a commander's profile.</summary>
/// <param name="Id">The squadron's id on Inara.</param>
/// <param name="Name">Its name.</param>
/// <param name="MembersCount">How many members it has.</param>
/// <param name="MemberRank">The commander's rank in it.</param>
/// <param name="InaraUrl">Its page on Inara.</param>
public sealed record InaraSquadron(long? Id, string? Name, int? MembersCount, string? MemberRank, string? InaraUrl);

/// <summary>The main ship in a commander's profile.</summary>
/// <param name="Type">The type of ship.</param>
/// <param name="Name">The name the commander gave it.</param>
/// <param name="Ident">Its ident.</param>
/// <param name="Role">What the commander uses it for.</param>
public sealed record InaraMainShip(string? Type, string? Name, string? Ident, string? Role);

/// <summary>A recent community goal.</summary>
/// <param name="Title">Its title.</param>
/// <param name="StarSystem">The system it is run from.</param>
/// <param name="Station">The station it is run from.</param>
/// <param name="Expires">When it ends.</param>
/// <param name="TierReached">The tier reached so far.</param>
/// <param name="TierMax">The highest tier.</param>
/// <param name="ContributorsNum">How many commanders have contributed.</param>
/// <param name="ContributionsTotal">How much they contributed in total.</param>
/// <param name="IsCompleted">Whether it is over, or null when Inara didn't say.</param>
/// <param name="LastUpdate">When Inara last got news of it.</param>
/// <param name="Objective">What to do, as text.</param>
/// <param name="Reward">The reward, as text.</param>
/// <param name="Description">The story behind it, as text.</param>
/// <param name="InaraUrl">Its page on Inara.</param>
/// <remarks>Members are null when Inara leaves them out. Inara sends no id for a goal.</remarks>
public sealed record InaraCommunityGoal(
    string Title, string? StarSystem, string? Station, DateTimeOffset? Expires, int? TierReached, int? TierMax,
    long? ContributorsNum, long? ContributionsTotal, bool? IsCompleted, DateTimeOffset? LastUpdate,
    string? Objective, string? Reward, string? Description, string? InaraUrl);

internal static class InaraJson
{
    public static string? Str(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static double? Dbl(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null;

    public static long? Lng(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var d) ? d : null;

    /// <summary>An <see cref="int"/> field; values outside the int range are treated as missing rather than wrapped.</summary>
    public static int? Int(JsonElement e, string name)
        => Lng(e, name) is { } l && l >= int.MinValue && l <= int.MaxValue ? (int)l : null;

    public static bool? Bool(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    public static IEnumerable<JsonElement> Arr(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object) : Enumerable.Empty<JsonElement>();

    /// <summary>The strings in an array field; anything else in it is skipped.</summary>
    public static IReadOnlyList<string> Strings(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? [.. v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)] : [];

    public static DateTimeOffset? Date(JsonElement e, string name)
        => Str(e, name) is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
}

/// <summary>
/// Defensive parsers from Inara <c>eventData</c> to the typed records. A row with none of its
/// recognised key fields is treated as malformed (null) rather than reported as an all-empty record,
/// so a reply of another shape fails safe instead of looking like real data.
/// </summary>
internal static class InaraReadParsers
{
    /// <summary>Parses an object profile; throws <see cref="FormatException"/> when no recognised profile field is present.</summary>
    public static InaraCommanderProfile? Profile(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return null;
        var name = InaraJson.Str(d, "commanderName");
        var user = InaraJson.Str(d, "userName");
        var url = InaraJson.Str(d, "inaraURL");
        var ranks = InaraJson.Arr(d, "commanderRanksPilot")
            .Select(r => InaraJson.Str(r, "rankName") is { Length: > 0 } n ? new InaraRank(n, InaraJson.Int(r, "rankValue"), InaraJson.Dbl(r, "rankProgress")) : null)
            .OfType<InaraRank>().ToList();
        var others = InaraJson.Strings(d, "otherNamesFound");
        if (name is null && user is null && url is null && ranks.Count == 0 && others.Count == 0)
            throw new FormatException("profile reply has no recognised fields");

        return new(name, user, url, InaraJson.Str(d, "avatarImageURL"),
            InaraJson.Str(d, "preferredGameRole"), InaraJson.Str(d, "preferredAllegianceName"), InaraJson.Str(d, "preferredPowerName"),
            Squadron(d), MainShip(d), ranks, others);
    }

    private static InaraSquadron? Squadron(JsonElement profile)
    {
        // The documentation writes these with a capital S, unlike every other field: take either.
        if (!profile.TryGetProperty("commanderSquadron", out var s) || s.ValueKind != JsonValueKind.Object) return null;
        var squadron = new InaraSquadron(
            InaraJson.Lng(s, "SquadronID") ?? InaraJson.Lng(s, "squadronID"),
            InaraJson.Str(s, "SquadronName") ?? InaraJson.Str(s, "squadronName"),
            InaraJson.Int(s, "SquadronMembersCount") ?? InaraJson.Int(s, "squadronMembersCount"),
            InaraJson.Str(s, "SquadronMemberRank") ?? InaraJson.Str(s, "squadronMemberRank"),
            InaraJson.Str(s, "inaraURL"));
        return squadron.Id is null && squadron.Name is null ? null : squadron;
    }

    private static InaraMainShip? MainShip(JsonElement profile)
    {
        if (!profile.TryGetProperty("commanderMainShip", out var s) || s.ValueKind != JsonValueKind.Object) return null;
        var ship = new InaraMainShip(InaraJson.Str(s, "shipType"), InaraJson.Str(s, "shipName"), InaraJson.Str(s, "shipIdent"), InaraJson.Str(s, "shipRole"));
        return ship.Type is null && ship.Name is null ? null : ship;
    }

    public static InaraCommunityGoal? Goal(JsonElement d)
        => InaraJson.Str(d, "communitygoalName") is not { Length: > 0 } title ? null : new(
            title, InaraJson.Str(d, "starsystemName"), InaraJson.Str(d, "stationName"), InaraJson.Date(d, "goalExpiry"),
            InaraJson.Int(d, "tierReached"), InaraJson.Int(d, "tierMax"),
            InaraJson.Lng(d, "contributorsNum"), InaraJson.Lng(d, "contributionsTotal"),
            InaraJson.Bool(d, "isCompleted"), InaraJson.Date(d, "lastUpdate"),
            InaraJson.Str(d, "goalObjectiveText"), InaraJson.Str(d, "goalRewardText"), InaraJson.Str(d, "goalDescriptionText"),
            InaraJson.Str(d, "inaraURL"));
}
