using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using EDNexus.Core.Exploration;
using EDNexus.Core.State;
using Strings = EDNexus.App.Resources.ExplorationSessionCardStrings;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Exploration Session card: what this session's scanning and mapping is estimated to be worth, how far
/// the commander has jumped, the current system's share, and the facts about the body last scanned or
/// approached, so they need not open the system map.
/// </summary>
/// <remarks>
/// Reads <see cref="ExplorationTracker.Snapshot"/> each tick; lists are rebuilt only when a row changed,
/// so the card does not flicker. A fact the journal did not report is left off rather than shown as zero.
/// </remarks>
public sealed partial class ExplorationSessionCardViewModel : CardViewModel
{
    public ExplorationSessionCardViewModel(DashboardContext context)
        : base(context, "exploration-session", Strings.Get("Title"), 452) { }

    /// <summary>False when there is nothing at all to show; the card then explains itself.</summary>
    [ObservableProperty] private bool _hasData;

    [ObservableProperty] private string _sinceText = "";
    [ObservableProperty] private string _sessionValue = "";
    [ObservableProperty] private string _sessionSplit = "";
    [ObservableProperty] private string _jumps = "";
    [ObservableProperty] private string _distance = "";
    [ObservableProperty] private string _systems = "";

    [ObservableProperty] private bool _hasSystem;
    [ObservableProperty] private string _systemName = "";
    [ObservableProperty] private string _systemValue = "";
    [ObservableProperty] private string _systemSplit = "";
    [ObservableProperty] private bool _allBodiesFound;

    [ObservableProperty] private bool _hasBody;
    [ObservableProperty] private string _bodyName = "";
    [ObservableProperty] private string _bodyClass = "";

    /// <summary>Counts beyond the headline: bodies scanned and mapped, first discoveries, longest jump.</summary>
    public ObservableCollection<ExplorationDetailRow> SessionRows { get; } = new();

    /// <summary>The current system's progress rows.</summary>
    public ObservableCollection<ExplorationDetailRow> SystemRows { get; } = new();

    /// <summary>The focused body's facts, only those the journal reported.</summary>
    public ObservableCollection<ExplorationDetailRow> BodyRows { get; } = new();

    /// <summary>Static labels, exposed so the view binds through the view model.</summary>
    public string EmptyText => Strings.Get("Empty");
    public string SessionHeader => Strings.Get("SessionHeader");
    public string EstimatedValueLabel => Strings.Get("EstimatedValue");
    public string EstimateNote => Strings.Get("EstimateNote");
    public string JumpsLabel => Strings.Get("Jumps");
    public string DistanceLabel => Strings.Get("Distance");
    public string SystemsLabel => Strings.Get("Systems");
    public string SystemHeader => Strings.Get("SystemHeader");
    public string AllBodiesFoundText => Strings.Get("AllBodiesFound");
    public string BodyHeader => Strings.Get("BodyHeader");

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => HasData
            ? JoinSummary(SessionValue, $"{SystemsLabel} {Systems}", $"{JumpsLabel} {Jumps}", $"{DistanceLabel} {Distance}")
            : EmptyText;

    public override void Update(CommanderState s) => Show(Context.Host.ExplorationProgress.Snapshot);

    /// <summary>Fill the card from a snapshot. Internal so tests can drive it directly.</summary>
    internal void Show(ExplorationSnapshot snap)
    {
        HasData = !snap.IsEmpty;

        SinceText = snap.SessionStartedAt is { } at ? Strings.Since(at) : "";
        SessionValue = Strings.Credits(snap.Session.Total);
        SessionSplit = Strings.ScanMapSplit(snap.Session.ScanValue, snap.Session.MappingValue);
        Jumps = Strings.Count(snap.Travel.Jumps);
        Distance = Strings.LightYears(snap.Travel.DistanceLy);
        Systems = Strings.Count(snap.Travel.SystemsVisited);
        Replace(SessionRows, BuildSessionRows(snap));

        HasSystem = snap.System is not null;
        if (snap.System is { } sys)
        {
            SystemName = sys.Name.Length > 0 ? sys.Name : "—";
            SystemValue = Strings.Credits(sys.Cartography.Total);
            SystemSplit = Strings.ScanMapSplit(sys.Cartography.ScanValue, sys.Cartography.MappingValue);
            AllBodiesFound = sys.AllBodiesFound;
            Replace(SystemRows, BuildSystemRows(sys));
        }
        else
        {
            AllBodiesFound = false;
            SystemRows.Clear();
        }

        HasBody = snap.FocusBody is not null;
        if (snap.FocusBody is { } body)
        {
            BodyName = ShortName(body.Name, snap.System?.Name);
            BodyClass = ClassText(body);
            Replace(BodyRows, BuildBodyRows(body));
        }
        else
        {
            BodyRows.Clear();
        }
    }

    public override void Reset()
    {
        HasData = false;
        HasSystem = false;
        HasBody = false;
        SessionRows.Clear();
        SystemRows.Clear();
        BodyRows.Clear();
    }

    internal static List<ExplorationDetailRow> BuildSessionRows(ExplorationSnapshot snap)
    {
        var c = snap.Session;
        var rows = new List<ExplorationDetailRow>
        {
            Row("BodiesScanned", Strings.Count(c.BodiesScanned)),
            Row("BodiesMapped", Strings.Count(c.BodiesMapped)),
        };
        if (c.EfficientMaps > 0) rows.Add(Row("EfficientMaps", Strings.Count(c.EfficientMaps)));
        if (c.FirstDiscoveries > 0) rows.Add(Row("FirstDiscoveries", Strings.Count(c.FirstDiscoveries)));
        if (c.FirstMapped > 0) rows.Add(Row("FirstMapped", Strings.Count(c.FirstMapped)));
        if (snap.SystemsFullyScanned > 0) rows.Add(Row("SystemsFullyScanned", Strings.Count(snap.SystemsFullyScanned)));
        if (snap.Travel.LongestJumpLy > 0) rows.Add(Row("LongestJump", Strings.LightYears(snap.Travel.LongestJumpLy)));
        return rows;
    }

    internal static List<ExplorationDetailRow> BuildSystemRows(ExplorationSystem sys)
    {
        var c = sys.Cartography;
        var rows = new List<ExplorationDetailRow>
        {
            Row("BodiesScanned", sys.BodyCount is int total ? Strings.ScannedOfTotal(c.BodiesScanned, total) : Strings.Count(c.BodiesScanned)),
            Row("BodiesMapped", Strings.Count(c.BodiesMapped)),
        };
        if (c.FirstDiscoveries > 0) rows.Add(Row("FirstDiscoveries", Strings.Count(c.FirstDiscoveries)));
        return rows;
    }

    internal static List<ExplorationDetailRow> BuildBodyRows(BodyDetails b)
    {
        var rows = new List<ExplorationDetailRow>();
        void Add(string key, string? value)
        {
            if (value is { Length: > 0 }) rows.Add(Row(key, value));
        }

        Add("ArrivalDistance", b.DistanceLs is double ls ? Strings.LightSeconds(ls) : null);
        Add("Mass", b.Mass is double m ? Strings.Mass(m, b.IsStar) : null);
        Add("Radius", b.RadiusKm is double km ? Strings.Kilometres(km) : null);
        Add("Gravity", b.GravityG is double g ? Strings.Gravity(g) : null);
        Add("Temperature", b.TemperatureK is double k ? Strings.Kelvin(k) : null);
        if (!b.IsStar)
        {
            Add("Pressure", b.PressureAtm is double p && p > 0 ? Strings.Atmospheres(p) : null);
            Add("Atmosphere", b.Atmosphere is null ? null : b.Atmosphere.Length > 0 ? Capitalise(b.Atmosphere) : Strings.Get("None"));
            Add("Volcanism", b.Volcanism is null ? null : b.Volcanism.Length > 0 ? Capitalise(b.Volcanism) : Strings.Get("None"));
            Add("Landable", b.Landable is bool landable ? Strings.Get(landable ? "Yes" : "No") : null);
        }
        Add("Signals", b.Signals.Count > 0 ? string.Join(", ", b.Signals.Select(s => Strings.Signal(s.Type, s.Count))) : null);

        var status = new List<string>();
        if (b.WasDiscovered == false) status.Add(Strings.Get("FirstDiscovery"));
        if (!b.IsStar && b.MappedByMe) status.Add(Strings.Get("MappedByYou"));
        else if (!b.IsStar && b.WasMapped == false) status.Add(Strings.Get("NotMappedByAnyone"));
        if (b.Landable == true && b.WasFootfalled == false) status.Add(Strings.Get("NoFootfall"));
        Add("Status", status.Count > 0 ? string.Join(" · ", status) : null);

        if (b.ScanValue > 0)
            Add("Value", b.IsStar ? Strings.StarValue(b.ScanValue) : Strings.PlanetValue(b.ScanValue, b.MappedValue));
        return rows;
    }

    /// <summary>"High metal content body · Terraformable", or "K4 Va star".</summary>
    internal static string ClassText(BodyDetails b)
    {
        if (b.Class.Length == 0) return "";
        if (b.IsStar) return Strings.StarClass(b.Class, b.StarSubclass, b.Luminosity).Trim();
        return b.Terraformable ? $"{b.Class} · {Strings.Get("Terraformable")}" : b.Class;
    }

    /// <summary>"Nervi 2 a" reads as "2 a" under a "Nervi" header; the main star keeps its full name.</summary>
    private static string ShortName(string name, string? system)
        => system is { Length: > 0 } && name.StartsWith(system + " ", StringComparison.OrdinalIgnoreCase)
            ? name[(system.Length + 1)..]
            : name.Length > 0 ? name : "—";

    /// <summary>The journal writes "thin sulphur dioxide atmosphere"; a row reads better capitalised.</summary>
    private static string Capitalise(string text)
        => text.Length == 0 ? text : char.ToUpper(text[0], System.Globalization.CultureInfo.CurrentCulture) + text[1..];

    private static ExplorationDetailRow Row(string key, string value) => new(Strings.Get(key), value);

    /// <summary>Swap the rows only when they changed, so the list does not redraw every tick.</summary>
    private static void Replace(ObservableCollection<ExplorationDetailRow> target, List<ExplorationDetailRow> rows)
    {
        if (target.SequenceEqual(rows)) return;
        target.Clear();
        foreach (var row in rows) target.Add(row);
    }
}

/// <summary>One label/value line on the Exploration Session card.</summary>
public sealed record ExplorationDetailRow(string Label, string Value);
