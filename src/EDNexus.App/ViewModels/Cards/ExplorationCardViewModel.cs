using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using EDNexus.Core.Exobio;
using EDNexus.Core.Exploration;
using EDNexus.Core.State;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Exploration card: where you are, the Discovery Estimator and the biology screen in one. Leads with
/// the system and your place in it (what the Location card used to show) —
/// every body known from the journal or Spansh, valued for mapping and for biology, terraformables
/// first — then what is on the body underfoot, how far the current three-sample run has got, and the
/// credits riding on the sampler. Keeps the old Exobiology card's id so saved layouts keep its slot.
/// </summary>
public sealed partial class ExplorationCardViewModel : CardViewModel
{
    /// <summary>Candidates listed on the card; the rest are long-shots not worth the space.</summary>
    private const int MaxPredictionLines = 6;

    private string _signature = "";
    private string _predictionSignature = "";

    private string _systemSignature = "";

    public ExplorationCardViewModel(DashboardContext context) : base(context, "exobio", "EXPLORATION", 452) { }

    // --- Where the commander is: what the Location card used to show. ---
    [ObservableProperty] private bool _hasLocation;
    [ObservableProperty] private string _body = "";
    [ObservableProperty] private string _locationStatus = "";

    // --- The system: what the Discovery Estimator shows. ---
    [ObservableProperty] private bool _hasSystem;
    [ObservableProperty] private string _systemName = "—";
    [ObservableProperty] private string _bodiesFound = "";
    [ObservableProperty] private string _unclaimedMap = "";
    [ObservableProperty] private string _bioTotal = "";
    [ObservableProperty] private string _lookupNote = "";

    /// <summary>Every body known in the system, terraformables first, then by estimated value.</summary>
    public ObservableCollection<SurveyBodyLine> SystemBodies { get; } = new();

    // --- "Bio signals here", from the FSS count or the richer DSS mapping. ---
    [ObservableProperty] private bool _hasBody;
    [ObservableProperty] private string _bodyName = "—";
    [ObservableProperty] private string _bodySignals = "";
    [ObservableProperty] private string _bodyGenera = "";
    [ObservableProperty] private string _bodyValue = "";
    [ObservableProperty] private bool _hasPredictions;
    [ObservableProperty] private string _predictionsHeader = "";

    /// <summary>The body was undiscovered when scanned — the heuristic for the 5× first-logged bonus.</summary>
    [ObservableProperty] private bool _isFirstDiscovery;

    /// <summary>Species the body's physics can grow, richest first, with how far apart to sample each.</summary>
    public ObservableCollection<PredictedBioLine> PredictedSpecies { get; } = new();

    // --- The run in progress. ---
    [ObservableProperty] private bool _hasScan;
    [ObservableProperty] private string _scanSpecies = "";
    [ObservableProperty] private string _scanProgress = "";
    [ObservableProperty] private double _scanFraction;
    [ObservableProperty] private string _scanValue = "";
    [ObservableProperty] private string _scanDistance = "";

    // --- Session tally. ---
    [ObservableProperty] private string _pendingValue = "0 cr";
    [ObservableProperty] private string _pendingSummary = "nothing sampled yet";
    [ObservableProperty] private string _soldValue = "0 cr";
    [ObservableProperty] private string _soldSummary = "";

    /// <summary>Completed samples waiting for a Vista Genomics terminal, most valuable first.</summary>
    public ObservableCollection<BioLine> Pending { get; } = new();

    /// <summary>True when there is nothing at all to show, so the card can explain itself.</summary>
    public bool NoExobio => !HasLocation && !HasSystem && !HasBody && !HasScan && Pending.Count == 0;

    /// <summary>The header (system name, body, docked status) shows once either the journal or the survey names a system.</summary>
    public bool ShowHeader => HasLocation || HasSystem;

    partial void OnHasLocationChanged(bool value)
    {
        OnPropertyChanged(nameof(NoExobio));
        OnPropertyChanged(nameof(ShowHeader));
    }

    partial void OnHasSystemChanged(bool value)
    {
        OnPropertyChanged(nameof(NoExobio));
        OnPropertyChanged(nameof(ShowHeader));
    }
    partial void OnHasBodyChanged(bool value) => OnPropertyChanged(nameof(NoExobio));
    partial void OnHasScanChanged(bool value) => OnPropertyChanged(nameof(NoExobio));

    public override void Update(CommanderState s)
    {
        UpdateSystem(Context.Host.Exploration.Current);
        UpdateLocation(s);

        var exo = Context.Host.Exobiology;

        UpdateBody(exo.CurrentBody);
        UpdateScan(exo.ActiveScan);
        UpdateSession(exo.Session, exo.NewDiscoveries);
    }

    /// <summary>
    /// The commander's whereabouts from the journal. The survey's system name wins when there is one
    /// (they agree in play); before any survey, this is what names the system.
    /// </summary>
    internal void UpdateLocation(CommanderState s)
    {
        HasLocation = s.StarSystem is { Length: > 0 };
        if (!HasSystem) SystemName = s.StarSystem ?? "—";
        Body = s.Body ?? "";
        // StationDisplayName, not StationName: on the commander's own carrier the journal reports
        // only the callsign, and "Docked · K7Q-B3L" tells them nothing they don't already know.
        LocationStatus = s.Docked ? $"Docked · {s.StationDisplayName}" : "In flight";
    }

    /// <summary>Refresh the system section; the body list is rebuilt only when a row actually changed.</summary>
    internal void UpdateSystem(SystemSurvey? survey)
    {
        if (survey is null)
        {
            HasSystem = false;
            _systemSignature = "";
            SystemBodies.Clear();
            return;
        }

        HasSystem = true;
        SystemName = survey.SystemName;
        BodiesFound = survey.BodyCount is int total
            ? $"{survey.Found} / {total} bodies"
            : survey.Found == 1 ? "1 body found" : $"{survey.Found} bodies found";
        UnclaimedMap = Money(survey.UnclaimedMapValue);
        var bio = survey.BioValue;
        BioTotal = bio.Max > 0 ? Range(bio.Min, bio.Max) : "";
        LookupNote = survey.Lookup switch
        {
            LookupStatus.Off => "Spansh lookup off",
            LookupStatus.Pending => "Checking Spansh…",
            LookupStatus.NotFound => "Not on Spansh yet: nobody has reported this system",
            LookupStatus.Failed => "Spansh lookup failed",
            _ => "",
        };

        var lines = survey.Bodies.Select(b => SurveyBodyLine.From(b, survey.SystemName)).ToList();
        var signature = string.Join("|", lines);
        if (signature == _systemSignature) return;
        _systemSignature = signature;

        SystemBodies.Clear();
        foreach (var line in lines) SystemBodies.Add(line);
    }

    private void UpdateBody(BodyBioSignals? body)
    {
        if (body is null)
        {
            HasBody = false;
            IsFirstDiscovery = false;
            UpdatePredictions(Array.Empty<BioPrediction>());
            return;
        }

        HasBody = true;
        BodyName = body.BodyName;
        IsFirstDiscovery = body.IsUndiscovered;
        BodySignals = body.SignalCount == 1 ? "1 bio signal" : $"{body.SignalCount} bio signals";

        // An FSS pass gives a count and nothing else; only the DSS names what is down there.
        BodyGenera = body.Genera.Count > 0
            ? string.Join(" · ", body.Genera.Select(g => $"{g.Name} ({g.SampleDistanceMeters} m)"))
            : body.Predictions.Count > 0
                ? "Map the body (DSS) to confirm which of these are here"
                : "Map the body (DSS) to identify the genera";

        BodyValue = body.ValueRange is { } range
            ? Range(range.Min, range.Max)
            : "";

        // Physics alone roughly doubles the genera actually present, so only call it "likely" once a DSS narrows it.
        PredictionsHeader = body.Genera.Count > 0 ? "LIKELY SPECIES · SAMPLE DISTANCE" : "POSSIBLE SPECIES · SAMPLE DISTANCE";
        UpdatePredictions(body.Predictions);
    }

    /// <summary>Rebuild the candidate list only when it actually changed, so the card doesn't flicker every tick.</summary>
    private void UpdatePredictions(IReadOnlyList<BioPrediction> predictions)
    {
        var shown = predictions.Take(MaxPredictionLines).ToList();
        HasPredictions = shown.Count > 0;

        var signature = string.Join("|", shown.Select(p => $"{p.Species.Symbol}:{p.EstimatedValue}"));
        if (signature == _predictionSignature) return;
        _predictionSignature = signature;

        PredictedSpecies.Clear();
        foreach (var p in shown)
            PredictedSpecies.Add(new PredictedBioLine(
                p.Species.Name,
                p.SampleDistanceMeters > 0 ? $"{p.SampleDistanceMeters} m" : "",
                Money(p.EstimatedValue),
                p.IsFirstDiscovery
                    ? $"{Money(p.BaseValue)} base × 5 if first logged"
                    : $"{Money(p.BaseValue)} base"));
    }

    private void UpdateScan(OrganicScan? scan)
    {
        if (scan is null)
        {
            HasScan = false;
            ScanDistance = "";
            return;
        }

        HasScan = true;
        ScanSpecies = scan.SpeciesName;
        ScanProgress = scan.Progress;
        ScanFraction = Math.Clamp(scan.Samples / 3.0, 0, 1);
        ScanValue = scan.Value > 0 ? $"{Money(scan.Value)} when complete" : "value unknown";
        ScanDistance = scan.SampleDistanceMeters > 0 ? $"{scan.SampleDistanceMeters} m between samples" : "";
    }

    private void UpdateSession(ExobiologySession session, int newDiscoveries)
    {
        PendingValue = Money(session.PendingValue);
        PendingSummary = session.Pending.Count switch
        {
            0 => "nothing sampled yet",
            1 => "1 sample to sell",
            var n => $"{n} samples to sell",
        };

        SoldValue = Money(session.SoldValue);
        SoldSummary = session.SoldCount == 0
            ? "none sold this session"
            : session.SoldBonus > 0
                ? $"{session.SoldCount} sold · {Money(session.SoldBonus)} first-logged bonus"
                : $"{session.SoldCount} sold this session";

        if (newDiscoveries > 0)
            SoldSummary += newDiscoveries == 1
                ? " · 1 new discovery"
                : $" · {newDiscoveries} new discoveries";

        var signature = string.Join("|", session.Pending.Select(p => $"{p.SpeciesName}:{p.BodyName}:{p.Value}"));
        if (signature == _signature) return;
        _signature = signature;

        Pending.Clear();
        foreach (var p in session.Pending)
            Pending.Add(new BioLine(p.SpeciesName, p.BodyName, Money(p.Value), Money(p.Value * 5)));
        OnPropertyChanged(nameof(NoExobio));
    }

    public override void Reset()
    {
        _signature = "";
        _predictionSignature = "";
        _systemSignature = "";
        Pending.Clear();
        SystemBodies.Clear();
        HasSystem = false;
        HasLocation = false;
        PredictedSpecies.Clear();
        HasBody = false;
        HasScan = false;
        HasPredictions = false;
        IsFirstDiscovery = false;
    }

    /// <summary>"3M – 95.1M cr": a low–high estimate, with the unit once.</summary>
    internal static string Range(long min, long max)
        => min == max ? Money(max) : $"{Money(min).Replace(" cr", "")} – {Money(max)}";

    /// <summary>Exobiology payouts run to tens of millions, so abbreviate rather than print every digit.</summary>
    internal static string Money(long credits) => credits switch
    {
        0 => "0 cr",
        >= 1_000_000 => $"{credits / 1_000_000.0:0.#}M cr",
        >= 1_000 => $"{credits / 1_000.0:0.#}k cr",
        _ => $"{credits:N0} cr",
    };
}

/// <summary>
/// One predicted species on the card: its name, how far apart to take its samples, and the expected
/// payout — five times the base on an undiscovered body — with the base spelled out in <see cref="PayoutTip"/>.
/// </summary>
public sealed record PredictedBioLine(string Name, string Distance, string Payout, string PayoutTip);

/// <summary>
/// One analysed sample waiting to be sold: what it is, where it came from, and what it pays —
/// with <see cref="FirstLogged"/> showing the five-times figure if nobody has logged it before.
/// </summary>
public sealed record BioLine(string Species, string Body, string Value, string FirstLogged);

/// <summary>
/// One body in the system list: a short name, its class, distance, what mapping it pays (stars: the
/// scan), its bio estimate, tags worth knowing at a glance, and where the facts came from.
/// </summary>
/// <param name="Tags">e.g. "first discovery · first footfall · 2 bio · mapped".</param>
/// <param name="ValueTip">Scan and map values spelled out for the tooltip.</param>
public sealed record SurveyBodyLine(
    string Name,
    string Class,
    string Distance,
    string MapValue,
    string BioValue,
    string Tags,
    bool Terraformable,
    string Source,
    bool FromApi,
    string ValueTip)
{
    internal static SurveyBodyLine From(SurveyBody b, string systemName)
    {
        // "Nervi 2 a" reads as "2 a" under a "Nervi" header; the main star keeps its full name.
        var name = b.Name.StartsWith(systemName + " ", StringComparison.OrdinalIgnoreCase)
            ? b.Name[(systemName.Length + 1)..]
            : b.Name;

        var tags = new List<string>();
        if (b.FirstDiscovery) tags.Add("first discovery");
        if (b.FirstFootfall && b.BioSignals > 0) tags.Add("first footfall");
        if (b.BioSignals > 0) tags.Add($"{b.BioSignals} bio{(b.GeneraFromApi ? " (Spansh genera)" : "")}");
        if (b.MappedByMe) tags.Add("mapped");

        var value = b.IsStar ? b.ScanValue : b.MapValue;
        return new SurveyBodyLine(
            name,
            ShortClass(b),
            b.DistanceLs is double ls ? $"{ls:N0} ls" : "",
            value > 0 ? ExplorationCardViewModel.Money(value) : "?",
            b.BioRange is { } r ? ExplorationCardViewModel.Range(r.Min, r.Max) : "",
            string.Join(" · ", tags),
            b.Terraformable,
            b.Source == BodySource.Journal ? "Journal" : "Spansh",
            b.Source != BodySource.Journal,
            b.IsStar
                ? $"Scan {ExplorationCardViewModel.Money(b.ScanValue)}"
                : $"Scan {ExplorationCardViewModel.Money(b.ScanValue)} · mapped {ExplorationCardViewModel.Money(b.MapValue)}"
                  + (b.Source == BodySource.Journal ? "" : " (estimate: assumes someone already mapped it)"));
    }

    private static string ShortClass(SurveyBody b)
    {
        if (b.IsStar) return b.Class.Length > 0 ? $"{b.Class} star" : "Star";
        var c = b.Class.ToLowerInvariant().Replace('-', ' ');
        return c switch
        {
            "" => "",
            _ when c.Contains("high metal") => "HMC",
            _ when c.Contains("metal rich") => "Metal-rich",
            _ when c.Contains("rocky ice") => "Rocky ice",
            _ when c.Contains("rocky") => "Rocky",
            _ when c.Contains("icy") => "Icy",
            _ when c.Contains("earthlike") || c.Contains("earth like") => "Earth-like",
            _ when c.Contains("water world") => "Water world",
            _ when c.Contains("ammonia") => "Ammonia world",
            _ when c.Contains("gas giant") => "Gas giant",
            _ => b.Class,
        };
    }
}
