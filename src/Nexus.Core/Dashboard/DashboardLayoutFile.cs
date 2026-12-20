using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nexus.Core.Dashboard;

/// <summary>
/// A dashboard arrangement in its portable, shareable form: just the card layout, and nothing else
/// from the app's settings.
/// </summary>
/// <remarks>
/// Settings live in per-user local app data rather than a cloud-synced folder, because the file
/// can also hold API keys and is rewritten on every layout tweak. Exporting the layout on its
/// own is how an arrangement moves between machines without carrying a credential with it or
/// inviting sync conflicts on a churning file.
/// </remarks>
public sealed class DashboardLayoutDocument
{
    /// <summary>Format version, so a future change can migrate rather than reject.</summary>
    public int Version { get; set; } = DashboardLayoutFile.CurrentVersion;

    /// <summary>
    /// Marker naming the app the layout is for (<see cref="DashboardLayoutFile.KindMarker"/>), to reject unrelated
    /// JSON politely. Null when the document has none, which is read as the reading app's own marker (as before
    /// the marker was per app).
    /// </summary>
    public string? Kind { get; set; }

    /// <summary>The cards, in the shape the settings file stores them.</summary>
    public List<CardLayout> Cards { get; set; } = new();
}

/// <summary>Reads and writes one app's <see cref="DashboardLayoutDocument"/> as JSON.</summary>
/// <remarks>
/// The kind marker keeps apps apart: a layout exported from one app is refused by another, whose card ids
/// mean nothing there.
/// </remarks>
public sealed class DashboardLayoutFile
{
    /// <summary>The format version written, and the newest one read.</summary>
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>A layout file for one app.</summary>
    /// <param name="kindMarker">Marker written into, and required of, every document (e.g. <c>ednexus.dashboard-layout</c>).</param>
    /// <param name="defaultFileName">Suggested file name when exporting (e.g. <c>ednexus-dashboard-layout.json</c>).</param>
    public DashboardLayoutFile(string kindMarker, string defaultFileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kindMarker);
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultFileName);
        KindMarker = kindMarker;
        DefaultFileName = defaultFileName;
    }

    /// <summary>
    /// The layout file named after <paramref name="identity"/>: kind <c>&lt;name&gt;.dashboard-layout</c> and file
    /// <c>&lt;name&gt;-dashboard-layout.json</c>, lower-cased.
    /// </summary>
    public static DashboardLayoutFile For(AppIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var name = identity.Name.ToLowerInvariant();
        return new DashboardLayoutFile($"{name}.dashboard-layout", $"{name}-dashboard-layout.json");
    }

    /// <summary>Marker identifying this app's layouts.</summary>
    public string KindMarker { get; }

    /// <summary>Suggested file name when exporting.</summary>
    public string DefaultFileName { get; }

    /// <summary>Serialise a layout for export.</summary>
    public string Write(IEnumerable<CardLayout> layout)
        => JsonSerializer.Serialize(
            new DashboardLayoutDocument { Kind = KindMarker, Cards = layout.Select(Copy).ToList() }, Options);

    /// <summary>
    /// Parse an exported layout. Returns null for anything that isn't one — a hand-edited file, a
    /// different app's JSON, or a newer format version — so a bad import is a no-op rather than a
    /// wrecked dashboard.
    /// </summary>
    public IReadOnlyList<CardLayout>? TryRead(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        DashboardLayoutDocument? doc;
        try
        {
            doc = JsonSerializer.Deserialize<DashboardLayoutDocument>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }

        if (doc is null) return null;
        if (doc.Kind is not null && !string.Equals(doc.Kind, KindMarker, StringComparison.OrdinalIgnoreCase)) return null;
        if (doc.Version is < 1 or > CurrentVersion) return null;

        // Entries without an id can't be matched to a card, so they'd only corrupt the ordering.
        var cards = doc.Cards.Where(c => !string.IsNullOrWhiteSpace(c.Id)).Select(Copy).ToList();
        return cards.Count == 0 ? null : cards;
    }

    /// <summary>Defensive copy, so an imported document can't alias the live layout objects.</summary>
    private static CardLayout Copy(CardLayout c) => new()
    {
        Id = c.Id,
        Order = c.Order,
        Visible = c.Visible,
        Width = c.Width,
        Collapsed = c.Collapsed,
        // Absent from files written before hand-placement existed, and the property initialiser
        // leaves those on automatic placement rather than pinning them all to column 0.
        Column = c.Column,
    };
}
