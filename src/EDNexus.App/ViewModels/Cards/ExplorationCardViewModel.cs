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
/// credits riding on the sampler. Down on the surface of a body with biology, the system section
/// steps aside so the card is about that body alone. Keeps the old Exobiology card's id so saved
/// layouts keep its slot.
/// </summary>
public sealed partial class ExplorationCardViewModel : CardViewModel
{
    /// <summary>Candidates listed for an unmapped body; the rest are long-shots not worth the space.</summary>
    private const int MaxPredictionLines = 6;

    /// <summary>The run drawn on a body row, so it is not drawn again in its own block.</summary>
    private (BodyKey Body, string Species)? _runOnRow;

    private string _predictionSignature = "";
    private BodyKey? _focusBody;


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

    // --- Before the scan: what other commanders have reported about this system. ---
    [ObservableProperty] private bool _hasDiscoveryBadge;
    [ObservableProperty] private string _discoveryBadge = "";
    [ObservableProperty] private string _discoveryBadgeTip = "";
    [ObservableProperty] private string _unreportedNote = "";

    // --- This session's first discoveries, first mapped bodies and first footfalls. ---
    [ObservableProperty] private bool _hasTally;
    [ObservableProperty] private string _tallyText = "";
    [ObservableProperty] private string _tallyBonus = "";
    [ObservableProperty] private string _tallyTip = "";

    /// <summary>Every body known in the system, terraformables first, then by estimated value.</summary>
    public ObservableCollection<SurveyBodyLine> SystemBodies { get; } = new();

    /// <summary>Landed, in the SRV or on foot on a body with biology: only that body is of interest.</summary>
    [ObservableProperty] private bool _surfaceFocus;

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

    /// <summary>
    /// Once mapped, one row per genus on the body. Before that, the species its physics can grow.
    /// Richest first, with how far apart to sample each.
    /// </summary>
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

    /// <summary>Finished samples are being carried to a Vista Genomics terminal.</summary>
    [ObservableProperty] private bool _hasSamples;

    /// <summary>True when there is nothing at all to show, so the card can explain itself.</summary>
    public bool NoExobio => !HasLocation && !HasSystem && !HasBody && !HasScan && !HasSamples;

    /// <summary>The header (system name, body, docked status) shows once either the journal or the survey names a system.</summary>
    public bool ShowHeader => (HasLocation || HasSystem) && !SurfaceFocus;

    /// <summary>The system section: bodies found, what is left to map, and the body list.</summary>
    public bool ShowSystem => HasSystem && !SurfaceFocus;

    partial void OnHasLocationChanged(bool value)
    {
        OnPropertyChanged(nameof(NoExobio));
        OnPropertyChanged(nameof(ShowHeader));
    }

    partial void OnHasSystemChanged(bool value)
    {
        OnPropertyChanged(nameof(NoExobio));
        OnPropertyChanged(nameof(ShowHeader));
        OnPropertyChanged(nameof(ShowSystem));
    }

    partial void OnSurfaceFocusChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowHeader));
        OnPropertyChanged(nameof(ShowSystem));
    }
    partial void OnHasBodyChanged(bool value) => OnPropertyChanged(nameof(NoExobio));
    partial void OnHasScanChanged(bool value) => OnPropertyChanged(nameof(NoExobio));
    partial void OnHasSamplesChanged(bool value) => OnPropertyChanged(nameof(NoExobio));

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => NoExobio ? "No system seen yet"
            : HasScan ? JoinSummary(ScanSpecies, ScanProgress, ScanValue)
            : SurfaceFocus ? JoinSummary(BodyName, BodySignals, BodyValue)
            : HasSystem ? JoinSummary(SystemName, HasDiscoveryBadge ? DiscoveryBadge : null, BodiesFound, $"{UnclaimedMap} left to map")
            : HasLocation ? JoinSummary(SystemName, LocationStatus)
            : JoinSummary(PendingValue, PendingSummary);

    public override void Update(CommanderState s)
    {
        UpdateSystem(Context.Host.Exploration.Current);
        UpdateLocation(s);

        var exo = Context.Host.Exobiology;

        UpdateBody(s, exo.CurrentBody, exo.Scans);
        UpdateScan(exo.ActiveScan);
        UpdateSamplingGuide(Context.Host.SampleSites.Guide(exo.ActiveScan, s.Position));
        UpdateSession(exo.Session, exo.NewDiscoveries);
        UpdateTally(Context.Host.ExplorationSession.Current);
    }

    /// <summary>The session tally line: counts, and what the first-discovery bonuses add.</summary>
    internal void UpdateTally(ExplorationSessionSummary tally)
    {
        HasTally = !tally.IsEmpty;
        if (!HasTally) return;
        TallyText = DiscoveryText.Tally(tally);
        TallyBonus = DiscoveryText.TallyBonus(tally, Money(tally.TotalBonus));
        TallyTip = DiscoveryText.TallyTip(tally, Money);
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
            HasDiscoveryBadge = false;
            UnreportedNote = "";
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

        // Before any scan: the source does not know the system, or knows only part of it.
        (HasDiscoveryBadge, DiscoveryBadge, DiscoveryBadgeTip) = survey.Discovery switch
        {
            SystemDiscovery.Undiscovered => (true, DiscoveryText.UndiscoveredBadge, DiscoveryText.UndiscoveredTip),
            SystemDiscovery.PartlyKnown => (true, DiscoveryText.PartlyKnownBadge, DiscoveryText.PartlyKnownTip),
            _ => (false, "", ""),
        };
        UnreportedNote = survey.UnreportedBodies is int unreported && unreported > 0 ? DiscoveryText.Unreported(unreported) : "";

        var lines = survey.Bodies.Select(b => SurveyBodyLine.From(b, survey.SystemName)).ToList();
        var signature = string.Join("|", lines);
        if (signature == _systemSignature) return;
        _systemSignature = signature;

        SystemBodies.Clear();
        foreach (var line in lines) SystemBodies.Add(line);
    }

    internal void UpdateBody(CommanderState s, BodyBioSignals? body, IReadOnlyList<OrganicScan> scans)
    {
        SurfaceFocus = OnSurface(s) && body is { SignalCount: > 0 };
        _focusBody = SurfaceFocus ? body!.Key : null;
        _runOnRow = null;

        if (body is null)
        {
            HasBody = false;
            IsFirstDiscovery = false;
            ShowLines(Array.Empty<PredictedBioLine>());
            return;
        }

        HasBody = true;
        BodyName = body.BodyName;
        IsFirstDiscovery = body.IsUndiscovered;
        BodySignals = body.SignalCount == 1 ? "1 bio signal" : $"{body.SignalCount} bio signals";

        // An FSS pass gives a count and nothing else; only the DSS names what is down there. Once it
        // has, the rows below name every genus, so there is nothing to add here.
        var mapped = body.Genera.Count > 0;
        BodyGenera = mapped ? ""
            : body.Predictions.Count > 0
                ? "Map the body (DSS) to confirm which of these are here"
                : "Map the body (DSS) to identify the genera";

        BodyValue = body.ValueRange is { } range
            ? Range(range.Min, range.Max)
            : "";

        // Physics alone roughly doubles the genera actually present, so only call it "possible" until a DSS narrows it.
        PredictionsHeader = mapped ? "Biologicals · sample distance" : "Possible species · sample distance";
        var lines = mapped
            ? GenusLines(body, scans)
            : body.Predictions.Take(MaxPredictionLines)
                .Select(p => Marked(SpeciesLine(p, ""), body, p.Species, scans))
                .ToList();
        var run = scans.FirstOrDefault(s => !s.Complete);
        if (run?.Species is { } species && run.Key == body.Key && lines.Any(l => l.IsSampling))
            _runOnRow = (body.Key, species.Symbol);
        ShowLines(lines);
    }

    private static bool OnSurface(CommanderState s)
        => s.Flight is FlightMode.Landed or FlightMode.Srv || (s.Flight == FlightMode.OnFoot && !s.Docked);

    /// <summary>
    /// One row for each genus the DSS found: the sampled species where there is one, the only species
    /// that fits where there is one, otherwise the genus with its candidates and the spread of payouts.
    /// </summary>
    private static List<PredictedBioLine> GenusLines(BodyBioSignals body, IReadOnlyList<OrganicScan> scans)
    {
        var lines = new List<(long Max, PredictedBioLine Line)>();
        foreach (var genus in body.Genera.DistinctBy(g => g.Symbol))
        {
            var candidates = body.Predictions.Where(p => p.Genus.Symbol == genus.Symbol).ToList();
            var sampled = body.Identified.FirstOrDefault(s => s.GenusSymbol == genus.Symbol);
            var distance = Metres(genus.SampleDistanceMeters);

            if (sampled is not null)
            {
                var prediction = candidates.FirstOrDefault();
                var value = prediction?.EstimatedValue
                    ?? scans.FirstOrDefault(s => s.Key == body.Key && s.Species?.Symbol == sampled.Symbol)?.Value
                    ?? sampled.Value;
                var line = prediction is not null
                    ? SpeciesLine(prediction, "")
                    : new PredictedBioLine(sampled.Name, distance, Money(value), $"{Money(sampled.Value)} base");
                lines.Add((value, Marked(line, body, sampled, scans)));
            }
            else if (candidates.Count == 1)
            {
                lines.Add((candidates[0].EstimatedValue, SpeciesLine(candidates[0], "")));
            }
            else if (candidates.Count > 1)
            {
                // Candidates arrive richest first; name them alphabetically.
                var names = string.Join(" or ", candidates.Select(p => ShortName(p.Species)).OrderBy(n => n, StringComparer.Ordinal));
                var min = candidates.Min(p => p.EstimatedValue);
                var max = candidates.Max(p => p.EstimatedValue);
                lines.Add((max, new PredictedBioLine(
                    genus.Name, distance, Range(min, max),
                    PayoutTip(candidates.Min(p => p.BaseValue), candidates.Max(p => p.BaseValue), candidates[0].IsFirstDiscovery),
                    names)));
            }
            else
            {
                // No body scan to predict from: all that is known is the genus's own spread.
                lines.Add((genus.MaxValue, new PredictedBioLine(
                    genus.Name, distance, Range(genus.MinValue, genus.MaxValue),
                    PayoutTip(genus.MinValue, genus.MaxValue, false), "species unknown")));
            }
        }

        return lines.OrderByDescending(l => l.Max).ThenBy(l => l.Line.Name, StringComparer.Ordinal).Select(l => l.Line).ToList();
    }

    /// <summary>
    /// What the commander has done about a species on this body: finished with it (crossed out, whether
    /// the data is still carried or already sold), part-way through it, or neither — including data
    /// lost by dying, which has to be collected again.
    /// </summary>
    private static PredictedBioLine Marked(
        PredictedBioLine line, BodyBioSignals body, BioSpecies species, IReadOnlyList<OrganicScan> scans)
    {
        if (body.Identified.All(s => s.Symbol != species.Symbol)) return line;

        var run = scans.FirstOrDefault(s => s.Key == body.Key && s.Species?.Symbol == species.Symbol);
        if (run?.Complete == true || body.Sold.Any(s => s.Symbol == species.Symbol))
            return line with { IsCollected = true };
        if (run is null) return line with { Detail = "identified" };

        // Scans arrive newest first: only the latest unfinished run is the one the suit is on.
        var current = ReferenceEquals(run, scans.FirstOrDefault(s => !s.Complete));
        return line with { Detail = $"sampling {run.Progress}", SampleFraction = current ? run.Samples / 3.0 : 0 };
    }

    private static PredictedBioLine SpeciesLine(BioPrediction p, string detail) => new(
        p.Species.Name,
        Metres(p.SampleDistanceMeters),
        Money(p.EstimatedValue),
        PayoutTip(p.BaseValue, p.BaseValue, p.IsFirstDiscovery),
        detail);

    private static string PayoutTip(long minBase, long maxBase, bool firstDiscovery)
        => firstDiscovery ? $"{Range(minBase, maxBase)} base × 5 if first logged" : $"{Range(minBase, maxBase)} base";

    private static string Metres(int metres) => metres > 0 ? $"{metres} m" : "";

    /// <summary>"Concha Labiata" reads as "Labiata" on a row already headed "Concha".</summary>
    private static string ShortName(BioSpecies s)
        => s.Name.StartsWith(s.Genus + " ", StringComparison.OrdinalIgnoreCase) ? s.Name[(s.Genus.Length + 1)..] : s.Name;

    /// <summary>Rebuild the list only when it actually changed, so the card doesn't flicker every tick.</summary>
    private void ShowLines(IReadOnlyList<PredictedBioLine> lines)
    {
        HasPredictions = lines.Count > 0;

        var signature = string.Join("|", lines);
        if (signature == _predictionSignature) return;
        _predictionSignature = signature;

        PredictedSpecies.Clear();
        foreach (var line in lines) PredictedSpecies.Add(line);
    }

    internal void UpdateScan(OrganicScan? scan)
    {
        // Down on one body, a run left unfinished on another is not what the card is about; and a run
        // already drawn on its body's row needs no second block.
        if (scan is null || (_focusBody is BodyKey here && scan.Key != here)
            || (scan.Species is { } species && _runOnRow == (scan.Key, species.Symbol)))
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

    // --- Sampling guide: how far from earlier samples of the species in progress (#185). ---
    [ObservableProperty] private bool _hasSamplingGuide;
    [ObservableProperty] private string _samplingGuideText = "";
    [ObservableProperty] private bool _isSamplingClear;
    [ObservableProperty] private bool _isSamplingTooClose;
    [ObservableProperty] private bool _isSamplingUnknown;

    /// <summary>
    /// The sampling guide line: clear (good), too close (warning) or not yet measurable (dim). Hidden when no
    /// run is in progress, and while away from the run's body (the run block already says where it is).
    /// </summary>
    internal void UpdateSamplingGuide(SamplingGuide? guide)
    {
        HasSamplingGuide = guide is { OnBody: true };
        if (!HasSamplingGuide)
        {
            SamplingGuideText = "";
            IsSamplingClear = IsSamplingTooClose = IsSamplingUnknown = false;
            return;
        }

        SamplingGuideText = guide!.Summary;
        IsSamplingClear = guide.Clear == true;
        IsSamplingTooClose = guide.Clear == false;
        IsSamplingUnknown = guide.Clear is null;
    }

    internal void UpdateSession(ExobiologySession session, int newDiscoveries)
    {
        HasSamples = session.Pending.Count > 0;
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
    }

    public override void Reset()
    {
        _runOnRow = null;
        _predictionSignature = "";
        _systemSignature = "";
        HasSamples = false;
        SystemBodies.Clear();
        HasSystem = false;
        HasDiscoveryBadge = false;
        UnreportedNote = "";
        HasTally = false;
        HasLocation = false;
        PredictedSpecies.Clear();
        HasBody = false;
        HasScan = false;
        HasPredictions = false;
        IsFirstDiscovery = false;
        SurfaceFocus = false;
        _focusBody = null;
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
/// One biology row on the card: a species (or a genus whose species is still open), how far apart to
/// take its samples, and the expected payout — five times the base on a first-footfall body — with
/// the base spelled out in <see cref="PayoutTip"/>.
/// </summary>
/// <param name="Detail">The sampling state, or the species still in the running. Empty when there is nothing to add.</param>
/// <param name="SampleFraction">How far the run in progress has got, 0 to 1; 0 on every other row.</param>
/// <param name="IsCollected">All three samples are in, so the row is crossed out.</param>
public sealed record PredictedBioLine(
    string Name, string Distance, string Payout, string PayoutTip, string Detail = "", double SampleFraction = 0,
    bool IsCollected = false)
{
    /// <summary>This row is the run the suit is part-way through, so it carries the progress bar.</summary>
    public bool IsSampling => SampleFraction > 0;
}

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
        if (b.FootfallUnknown) tags.Add(DiscoveryText.FootfallUnknownTag);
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
