using SignalThread.Internal;

namespace SignalThread.Orbit.Telemetry;

/// <summary>
/// Reads the telemetry settings a player may have put in the game's <c>user.cfg</c> (in the channel folder, such
/// as <c>...\StarCitizen\LIVE\user.cfg</c>). Lines are <c>name = value</c>; <c>;</c>, <c>--</c> and <c>#</c> start
/// comments. Read-only: this library never writes the game's files.
/// </summary>
public static class ScUserConfig
{
    /// <summary>The cvar that moves the telemetry service off <see cref="ScTelemetryProbe.DefaultPort"/>.</summary>
    public const string PortCvar = "grpc.client.server.port";

    private static readonly string[] FileNames = ["user.cfg", "USER.cfg"];

    /// <summary>
    /// The port from the first <c>user.cfg</c> under <paramref name="channelFolders"/> that sets a valid
    /// <see cref="PortCvar"/>, or null. Folders or files that don't exist or can't be read are skipped.
    /// </summary>
    public static int? ReadPort(IEnumerable<string> channelFolders)
    {
        ArgumentNullException.ThrowIfNull(channelFolders);
        foreach (var folder in channelFolders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var name in FileNames)
            {
                var path = Path.Combine(folder, name);
                string text;
                try
                {
                    if (!File.Exists(path)) continue;
                    text = File.ReadAllText(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LibraryFaults.Report("Star Citizen: read user.cfg", ex); continue; }
                if (ParsePort(text) is { } port) return port;
            }
        }
        return null;
    }

    /// <summary>The <see cref="PortCvar"/> value in a <c>user.cfg</c>'s text (the last one wins, as in the game), or null.</summary>
    public static int? ParsePort(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int? port = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = StripComment(raw).Trim();
            var eq = line.IndexOf('=');
            var (name, value) = eq >= 0 ? (line[..eq].Trim(), line[(eq + 1)..].Trim()) : SplitOnSpace(line);
            if (!string.Equals(name, PortCvar, StringComparison.OrdinalIgnoreCase)) continue;
            if (int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var p)
                && p is > 0 and <= 65535) port = p;
        }
        return port;
    }

    private static string StripComment(string line)
    {
        var cut = line.Length;
        foreach (var marker in new[] { ";", "--", "#" })
        {
            var i = line.IndexOf(marker, StringComparison.Ordinal);
            if (i >= 0 && i < cut) cut = i;
        }
        return line[..cut];
    }

    private static (string, string) SplitOnSpace(string line)
    {
        var sp = line.IndexOfAny([' ', '\t']);
        return sp < 0 ? (line, "") : (line[..sp], line[(sp + 1)..].Trim());
    }
}
