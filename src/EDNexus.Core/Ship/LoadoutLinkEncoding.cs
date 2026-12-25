using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Nexus.Core.Telemetry;

namespace EDNexus.Core.Ship;

/// <summary>
/// The parts every "open this build in a planner" link shares: deciding whether a journal text is a
/// <c>Loadout</c> worth exporting, and the gzip + URL-safe base64 packing both Coriolis and EDSY read.
/// </summary>
internal static class LoadoutLinkEncoding
{
    /// <summary>
    /// The compact raw text of <paramref name="loadoutJson"/> when it is a <c>Loadout</c> event with a
    /// non-empty <c>Modules</c> array, otherwise null. Never throws.
    /// </summary>
    public static string? ImportableLoadout(string? loadoutJson)
    {
        if (string.IsNullOrWhiteSpace(loadoutJson)) return null;

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(loadoutJson);
        }
        catch (JsonException ex)
        {
            Failures.Report("Loadout: read", ex);
            return null;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("event", out var ev) || ev.ValueKind != JsonValueKind.String ||
                ev.GetString() != "Loadout")
                return null;
            if (!root.TryGetProperty("Modules", out var modules) ||
                modules.ValueKind != JsonValueKind.Array || modules.GetArrayLength() == 0)
                return null;

            return root.GetRawText();
        }
    }

    /// <summary>
    /// Gzip the UTF-8 text, then base64 it with the URL-safe alphabet (<c>-</c> and <c>_</c>) and the
    /// padding percent-encoded as <c>%3D</c>, so the result can sit in a query string or URL fragment.
    /// </summary>
    public static string Encode(string json)
    {
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(Encoding.UTF8.GetBytes(json));

        return Convert.ToBase64String(compressed.ToArray())
            .Replace('+', '-')
            .Replace('/', '_')
            .Replace("=", "%3D");
    }
}
