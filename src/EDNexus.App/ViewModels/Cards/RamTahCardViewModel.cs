using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using EDNexus.Core.RamTah;
using EDNexus.Core.State;
using EDNexus.Core.Surface;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Ram Tah mission helper: what the active Ram Tah missions need against what the commander holds,
/// how recent ones ended, the Guardian items on hand, and where Guardian sites and obelisk data were
/// found on the commander's own visits (with distance and bearing when on the same body).
/// </summary>
public sealed partial class RamTahCardViewModel : CardViewModel
{
    private string _signature = "";

    public RamTahCardViewModel(DashboardContext context) : base(context, "ramtah", "RAM TAH", 452) { }

    [ObservableProperty] private bool _hasActive;
    [ObservableProperty] private bool _hasNeeds;
    [ObservableProperty] private bool _hasUnreportedNeeds;
    [ObservableProperty] private bool _hasEnded;
    [ObservableProperty] private bool _hasMissions;
    [ObservableProperty] private bool _hasHoldings;
    [ObservableProperty] private bool _hasLocations;
    [ObservableProperty] private string _summary = "";

    /// <summary>Inverse of <see cref="HasActive"/>, for the empty-state hint.</summary>
    public bool NoActive => !HasActive;

    partial void OnHasActiveChanged(bool value) => OnPropertyChanged(nameof(NoActive));

    /// <summary>Each required item across the active missions, held vs required.</summary>
    public ObservableCollection<RamTahNeedLine> Needs { get; } = new();

    /// <summary>Active missions, then recently ended ones with how they ended.</summary>
    public ObservableCollection<RamTahMissionLine> Missions { get; } = new();

    /// <summary>Guardian obelisk data and ancient artefacts held right now.</summary>
    public ObservableCollection<RamTahHoldingLine> Holdings { get; } = new();

    /// <summary>Guardian sites and obelisk data pick-ups the commander recorded.</summary>
    public ObservableCollection<RamTahLocationLine> Locations { get; } = new();

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => HasActive ? Summary : "No active Ram Tah mission";

    public override void Update(CommanderState s)
    {
        var snap = Context.Host.RamTah.Snapshot(s);
        var pos = s.Position;

        var signature = BuildSignature(snap, pos);
        if (signature == _signature) return;
        _signature = signature;

        HasActive = snap.Active.Count > 0;
        HasEnded = snap.Ended.Count > 0;

        var missing = snap.Needs.Count(n => !n.IsMet);
        Summary = !HasActive ? ""
            : $"{Plural(snap.Active.Count, "active mission")} · "
              + (snap.Needs.Count == 0 ? "requirements not reported"
                  : missing == 0 ? "everything needed is held" : $"{Plural(missing, "item")} still short");

        Needs.Clear();
        foreach (var n in snap.Needs)
            Needs.Add(new RamTahNeedLine(
                Name: n.DisplayName,
                Counts: $"{n.Held:N0} / {n.Required:N0}",
                Note: n.IsMet ? "ready" : $"{n.Missing:N0} to go",
                Where: SourceText(n.Source),
                IsMet: n.IsMet,
                IsShort: !n.IsMet));
        HasNeeds = Needs.Count > 0;
        HasUnreportedNeeds = snap.Active.Any(m => m.Requirements.Count == 0);

        var now = DateTimeOffset.UtcNow;
        Missions.Clear();
        foreach (var m in snap.Active)
            Missions.Add(MissionLine(m, now));
        foreach (var m in snap.Ended)
            Missions.Add(MissionLine(m, now));
        HasMissions = Missions.Count > 0;

        Holdings.Clear();
        foreach (var h in snap.Holdings)
            Holdings.Add(new RamTahHoldingLine(h.DisplayName, h.Held.ToString("N0", CultureInfo.CurrentCulture), h.Held > 0));
        HasHoldings = snap.Holdings.Any(h => h.Held > 0);

        Locations.Clear();
        foreach (var site in snap.Sites.Take(8))
            Locations.Add(new RamTahLocationLine(
                Title: site.Name,
                Where: JoinNonEmpty(site.Body, SurfaceCoordinates.Format(site.Latitude, site.Longitude, 3)),
                Range: RangeText(pos, site.Body, site.Latitude, site.Longitude),
                HasRange: pos is not null && SameBody(pos, site.Body)));
        foreach (var scan in snap.Scans.Take(8))
            Locations.Add(new RamTahLocationLine(
                Title: scan.MaterialName,
                Where: JoinNonEmpty(scan.Body, SurfaceCoordinates.Format(scan.Latitude, scan.Longitude, 3)),
                Range: RangeText(pos, scan.Body, scan.Latitude, scan.Longitude),
                HasRange: pos is not null && SameBody(pos, scan.Body)));
        HasLocations = Locations.Count > 0;
    }

    public override void Reset()
    {
        _signature = "";
        Needs.Clear();
        Missions.Clear();
        Holdings.Clear();
        Locations.Clear();
        Context.Host.RamTah.Clear();
    }

    private static RamTahMissionLine MissionLine(RamTahMission m, DateTimeOffset now)
    {
        var (status, isActive, isGood, isBad) = m.Status switch
        {
            RamTahMissionStatus.Active => (m.Expiry is { } e && e <= now ? "Expired" : "Active", true, false, false),
            RamTahMissionStatus.Completed => ("Completed", false, true, false),
            RamTahMissionStatus.Failed => ("Failed", false, false, true),
            RamTahMissionStatus.Abandoned => ("Abandoned", false, false, true),
            _ => ("Ended", false, false, false),
        };

        var parts = new List<string>();
        if (m.Requirements.Count > 0)
            parts.Add(string.Join(", ", m.Requirements.Select(r => $"{r.Required:N0}× {r.DisplayName}")));
        var where = JoinNonEmpty(m.DestinationStation, m.DestinationSystem);
        if (where.Length > 0) parts.Add(where);
        if (m.IsActive && m.Expiry is { } expiry && expiry > now)
            parts.Add($"{TimeLeftFormatter.Format(expiry - now)} left");

        return new RamTahMissionLine(m.Title, status, string.Join(" · ", parts), isActive, isGood, isBad);
    }

    private static bool SameBody(SurfacePosition pos, string? body)
        => body is not null && string.Equals(pos.BodyName, body, StringComparison.OrdinalIgnoreCase);

    /// <summary>"1.2 km · 140°" from where the commander stands, when they are on the same body.</summary>
    private static string RangeText(SurfacePosition? pos, string? body, double lat, double lon)
    {
        if (pos is null || !SameBody(pos, body)) return "";
        var bearing = pos.BearingTo(lat, lon).ToString("0", CultureInfo.CurrentCulture) + "°";
        return pos.DistanceTo(lat, lon) is double d ? $"{FormatDistance(d)} · {bearing}" : bearing;
    }

    private static string FormatDistance(double metres)
        => metres >= 1000
            ? (metres / 1000).ToString("0.0", CultureInfo.CurrentCulture) + " km"
            : metres.ToString("0", CultureInfo.CurrentCulture) + " m";

    private static string SourceText(RamTahItemSource source) => source switch
    {
        RamTahItemSource.Cargo => "in the hold",
        RamTahItemSource.Materials => "in materials",
        RamTahItemSource.ShipLocker => "in the ship locker",
        _ => "",
    };

    private static string Plural(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n:N0} {noun}s";

    private static string JoinNonEmpty(params string?[] parts)
        => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    /// <summary>What the card shows, as one string, so the 250 ms tick only rebuilds when something moved.</summary>
    private static string BuildSignature(RamTahSnapshot snap, SurfacePosition? pos)
    {
        var sb = new StringBuilder();
        foreach (var m in snap.Active.Concat(snap.Ended))
            sb.Append(m.MissionId).Append(':').Append(m.Status).Append(':').Append(m.DestinationStation).Append(':')
              .Append(m.Expiry is { } e ? (int)((e - DateTimeOffset.UtcNow).TotalMinutes) : 0).Append('|');
        sb.Append('#');
        foreach (var n in snap.Needs) sb.Append(n.DisplayName).Append(':').Append(n.Held).Append('/').Append(n.Required).Append('|');
        sb.Append('#');
        foreach (var h in snap.Holdings) sb.Append(h.Symbol).Append(':').Append(h.Held).Append('|');
        sb.Append('#').Append(snap.Sites.Count).Append(':').Append(snap.Scans.Count);
        if (snap.Sites.Count > 0) sb.Append(':').Append(snap.Sites[0].LastVisited.Ticks);
        if (snap.Scans.Count > 0) sb.Append(':').Append(snap.Scans[0].When.Ticks);
        // Position to ~10 m, so the range readout follows the commander without rebuilding every tick.
        if (pos is not null)
            sb.Append('#').Append(pos.BodyName).Append(':').Append(Math.Round(pos.Latitude, 4)).Append(',').Append(Math.Round(pos.Longitude, 4));
        return sb.ToString();
    }
}

/// <summary>One required item: held vs required and what is still to collect.</summary>
/// <param name="Counts">"held / required".</param>
/// <param name="Note">"ready" or "N to go".</param>
/// <param name="Where">Which inventory holds it, or blank.</param>
public sealed record RamTahNeedLine(string Name, string Counts, string Note, string Where, bool IsMet, bool IsShort);

/// <summary>One Ram Tah mission, active or ended.</summary>
/// <param name="Status">"Active", "Completed", "Failed", "Abandoned", "Expired" or "Ended".</param>
/// <param name="Detail">What it needs, where it is handed in and the time left.</param>
/// <param name="IsActive">Still held.</param>
/// <param name="IsGood">Ended well (completed).</param>
/// <param name="IsBad">Ended badly (failed or abandoned).</param>
public sealed record RamTahMissionLine(string Title, string Status, string Detail, bool IsActive, bool IsGood, bool IsBad);

/// <summary>A Guardian item and how many are held.</summary>
public sealed record RamTahHoldingLine(string Name, string Count, bool IsHeld);

/// <summary>A recorded Guardian site or obelisk data pick-up.</summary>
/// <param name="Where">Body and coordinates.</param>
/// <param name="Range">Distance and bearing from the commander, when on the same body.</param>
public sealed record RamTahLocationLine(string Title, string Where, string Range, bool HasRange);
