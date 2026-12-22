using System.Globalization;
using System.Text.RegularExpressions;

namespace SignalThread.Orbit.GameLog;

/// <summary>
/// One physical line of Game.log, split into its common prefix parts. A typical line is
/// <c>&lt;2026-10-03T18:00:30.000Z&gt; [Notice] &lt;Join PU&gt; address[...] shard[...] [Team_GameServices]</c>:
/// a UTC timestamp, an optional <c>[Level]</c>, an optional <c>&lt;Tag&gt;</c>, then free text.
/// </summary>
/// <param name="Timestamp">The line's UTC timestamp, or null when the line has none (header lines, continuations).</param>
/// <param name="Level">The severity in brackets (<c>Notice</c>, <c>Warning</c>, <c>Error</c>, <c>Trace</c>), or null.</param>
/// <param name="Tag">The event tag in angle brackets right after the level, or null.</param>
/// <param name="Body">Everything after the timestamp (and level and tag, when present), trimmed.</param>
/// <param name="Text">Everything after the timestamp, untrimmed at the start (continuation lines keep their indent).</param>
public sealed record GameLogLine(DateTimeOffset? Timestamp, string? Level, string? Tag, string Body, string Text)
{
    private static readonly Regex Prefix = new(
        @"^<(?<ts>\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?Z)>\s?(?<rest>.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex LevelTag = new(
        @"^(?:\[SPAM \d+\])?\[(?<level>Notice|Warning|Error|Trace|Info|Debug)\]\s*(?:<(?<tag>[^>]*)>)?\s*(?<body>.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Splits <paramref name="raw"/> into its parts. Never throws; an unrecognised line is all body.</summary>
    public static GameLogLine Parse(string raw)
    {
        raw ??= "";
        var line = raw.TrimEnd('\r', '\n');
        DateTimeOffset? ts = null;
        var rest = line;
        var m = Prefix.Match(line);
        if (m.Success)
        {
            if (DateTimeOffset.TryParse(m.Groups["ts"].Value, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
                ts = parsed;
            rest = m.Groups["rest"].Value;
        }

        var lt = LevelTag.Match(rest);
        if (lt.Success)
        {
            var tag = lt.Groups["tag"].Success ? lt.Groups["tag"].Value : null;
            return new GameLogLine(ts, lt.Groups["level"].Value, tag, lt.Groups["body"].Value.Trim(), rest);
        }
        return new GameLogLine(ts, null, null, rest.Trim(), rest);
    }
}
