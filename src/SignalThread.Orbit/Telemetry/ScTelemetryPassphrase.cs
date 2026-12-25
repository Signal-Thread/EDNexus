using System.Xml;
using SignalThread.Internal;

namespace SignalThread.Orbit.Telemetry;

/// <summary>
/// The telemetry passphrase the game asks every client for (Options &gt; Comms, FOIP, VR &amp; Head Tracking &gt;
/// Game Telemetry Passphrase). Sent as <c>authorization: Bearer &lt;passphrase&gt;</c> on every call.
/// <see cref="ToString"/> never shows it.
/// </summary>
public sealed class ScTelemetryPassphrase : IEquatable<ScTelemetryPassphrase>
{
    /// <summary>The longest passphrase the game accepts, in characters.</summary>
    public const int MaxLength = 128;

    /// <summary>What to tell the player when the game refuses the passphrase.</summary>
    public const string Hint =
        "Wrong or missing passphrase. Copy it from Options > Comms, FOIP, VR & Head Tracking > Game Telemetry Passphrase in the game.";

    private ScTelemetryPassphrase(string value) => Value = value;

    /// <summary>The passphrase itself. Keep it out of logs.</summary>
    public string Value { get; }

    /// <summary>The gRPC metadata value: <c>Bearer &lt;passphrase&gt;</c> ("Bearer " is case-sensitive).</summary>
    public string AuthorizationHeader => "Bearer " + Value;

    /// <summary>
    /// Trims <paramref name="text"/> and checks it: 1-128 printable ASCII characters. Returns null for
    /// blank or invalid text; <paramref name="error"/> says why when it was not blank.
    /// </summary>
    public static ScTelemetryPassphrase? Parse(string? text, out string? error)
    {
        error = null;
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        if (trimmed.Length > MaxLength) { error = $"The passphrase is longer than {MaxLength} characters."; return null; }
        foreach (var c in trimmed)
        {
            if (c < 0x20 || c > 0x7E) { error = "The passphrase may hold only printable ASCII characters."; return null; }
        }
        return new ScTelemetryPassphrase(trimmed);
    }

    /// <summary><see cref="Parse(string?, out string?)"/> without the reason.</summary>
    public static ScTelemetryPassphrase? Parse(string? text) => Parse(text, out _);

    /// <inheritdoc />
    public bool Equals(ScTelemetryPassphrase? other) => other is not null && string.Equals(Value, other.Value, StringComparison.Ordinal);
    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as ScTelemetryPassphrase);
    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);
    /// <inheritdoc />
    public override string ToString() => "ScTelemetryPassphrase(..)";
}

/// <summary>
/// Finds the passphrase the game saved in the player's profile when telemetry was turned on:
/// <c>&lt;channel&gt;\USER\Client\&lt;n&gt;\Profiles\default\attributes.xml</c>, row
/// <c>&lt;Attr name="GameTelemetryPassphrase" value="..."/&gt;</c>. Read-only.
/// </summary>
public static class ScPassphraseLocator
{
    /// <summary>The attribute row the game writes.</summary>
    public const string AttributeName = "GameTelemetryPassphrase";

    /// <summary>
    /// Every profile <c>attributes.xml</c> under the channel folders (such as <c>...\StarCitizen\LIVE</c>),
    /// newest modified first. Folders that don't exist are skipped.
    /// </summary>
    public static IReadOnlyList<string> ProfileFiles(IEnumerable<string> channelRoots)
    {
        var files = new List<(DateTime Modified, string Path)>();
        foreach (var root in channelRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var clients = Child(Child(root, "USER"), "Client");
            if (clients is null) continue;
            IEnumerable<string> clientDirs;
            try { clientDirs = Directory.EnumerateDirectories(clients).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LibraryFaults.Report("Star Citizen: read profile", ex); continue; }
            foreach (var client in clientDirs)
            {
                var file = Child(Child(Child(client, "Profiles"), "default"), "attributes.xml", file: true);
                if (file is null) continue;
                try { files.Add((File.GetLastWriteTimeUtc(file), file)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LibraryFaults.Report("Star Citizen: read profile", ex); }
            }
        }
        return files.OrderByDescending(f => f.Modified).ThenBy(f => f.Path, StringComparer.Ordinal).Select(f => f.Path).ToList();
    }

    /// <summary>The first valid passphrase in the channel folders' profiles (newest profile first), or null.</summary>
    public static ScTelemetryPassphrase? Find(IEnumerable<string> channelRoots)
    {
        foreach (var file in ProfileFiles(channelRoots))
        {
            string xml;
            try { xml = File.ReadAllText(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LibraryFaults.Report("Star Citizen: read profile", ex); continue; }
            if (FromAttributesXml(xml) is { } found) return found;
        }
        return null;
    }

    /// <summary>The passphrase in one profile's XML, or null when missing, blank, invalid or the XML is malformed.</summary>
    public static ScTelemetryPassphrase? FromAttributesXml(string xml)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true,
            });
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Name == "Attr"
                    && reader.GetAttribute("name") == AttributeName)
                    return ScTelemetryPassphrase.Parse(reader.GetAttribute("value"));
            }
        }
        catch (XmlException)
        {
            // Not the exception itself: it can quote the file, and the file holds the passphrase.
            LibraryFaults.ReportBadData("Star Citizen: read profile", "attributes.xml is not valid XML");
        }
        return null;
    }

    private static string? Child(string? dir, string name, bool file = false)
    {
        if (dir is null) return null;
        try
        {
            var entries = file ? Directory.EnumerateFiles(dir) : Directory.EnumerateDirectories(dir);
            return entries.FirstOrDefault(p => string.Equals(Path.GetFileName(p), name, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LibraryFaults.Report("Star Citizen: read profile", ex); return null; }
    }
}
