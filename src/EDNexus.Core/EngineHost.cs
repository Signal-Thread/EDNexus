using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using EDNexus.Core.Colonisation;
using EDNexus.Core.CommunityGoals;
using EDNexus.Core.Discord;
using EDNexus.Core.Engineering;
using EDNexus.Core.Exobio;
using EDNexus.Core.Exploration;
using EDNexus.Core.Factions;
using EDNexus.Core.Journal;
using Nexus.Core.Telemetry;
using SignalThread.Elite.Journal;
using EDNexus.Core.Market;
using EDNexus.Core.Mining;
using EDNexus.Core.Missions;
using EDNexus.Core.Navigation;
using EDNexus.Core.Ranks;
using EDNexus.Core.News;
using EDNexus.Core.Reporting;
using EDNexus.Core.Routes;
using EDNexus.Core.Session;
using EDNexus.Core.Settings;
using EDNexus.Core.State;
using EDNexus.Core.Stations;
using EDNexus.Core.Trade;
using EDNexus.Core.Twitch;
using EDNexus.Core.Voice;
using SignalThread.Elite.Edsm;
using SignalThread.Elite.EliteBgs;
using SignalThread.Elite.Galnet;
using SignalThread.Elite.RavenColonial;
using SignalThread.Elite.Spansh;
using Nexus.Core.Discord;

namespace EDNexus.Core;

/// <summary>
/// Bundles the engine wiring — event bus, commander state, journal watcher — and manages its
/// background lifetime. Both the UI and the CLI construct one of these instead of assembling the
/// pieces by hand.
/// </summary>
public sealed class EngineHost : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly StateTracker _tracker;
    private readonly JournalWatcher? _watcher;
    private readonly ReporterHost? _reporters;
    private readonly DiscordPresenceController? _discordPresence;
    private readonly RavenContributionSync? _ravenContributions;
    private readonly RavenCarrierCargoSync? _ravenCarrierCargo;
    private readonly ColonisationProjectPersistence? _colonisationProjects;
    private readonly TwitchStreamCardService? _twitchCard;
    private readonly StreamStateApiClient? _twitchCardClient;
    private readonly HttpClient _http;
    private readonly HttpClient? _carrierHttp;
    private readonly EliteBgsClient? _eliteBgs;
    private Task? _runTask;

    public JournalEventBus Bus { get; } = new();
    public CommanderState State { get; } = new();
    public ColonisationTracker Colonisation { get; }

    /// <summary>Which activity modes the commander is in, for automatic page switching. Live play only.</summary>
    public Modes.ModeDetector Modes { get; }
    public CarrierCargoTracker CarrierCargo { get; }

    /// <summary>Commodities listed for sale on the commander's own carrier.</summary>
    public Holdings.CarrierOrdersTracker CarrierOrders { get; }

    /// <summary>The own carrier's bank, services, docking and decommission, and the weekly upkeep they cost.</summary>
    public Carrier.CarrierFinanceTracker CarrierFinance { get; }

    /// <summary>Where the own carrier is along the plotted fleet-carrier route (the Route card sets the route).</summary>
    public Carrier.CarrierRouteProgress CarrierRoute { get; }

    /// <summary>The own carrier bar's on-foot stock, as of the last time it was opened.</summary>
    public Holdings.CarrierBarTracker CarrierBar { get; }

    /// <summary>On-foot materials in the ship locker and in the backpack, kept apart.</summary>
    public Holdings.OnFootHoldingsTracker OnFootHoldings { get; }
    public MarketTracker Market { get; }

    /// <summary>Engineering planner: pinned-blueprint material/engineer guidance. Reads static reference data.</summary>
    public EngineeringTracker Engineering { get; }

    /// <summary>Exobiology: body bio signals, three-sample scan progress, and the session's Vista Genomics tally.</summary>
    public ExobiologyTracker Exobiology { get; }

    /// <summary>Exobiology: where each organic sample was taken, for the sampling guide (#185).</summary>
    public SampleSiteTracker SampleSites { get; }

    /// <summary>The commander's ground targets: coordinates per body, the tracked one, and reaching it (#186).</summary>
    public Surface.GroundTargetTracker GroundTargets { get; }

    /// <summary>
    /// Surveys of the sites the commander visits (Guardian sites) and the points they marked there. Saved
    /// beside the settings only when settings are supplied (never by the CLI).
    /// </summary>
    public SiteSurveys.SiteSurveyService SiteSurveys { get; }

    /// <summary>
    /// Where the current play session starts and ends: the one definition every per-session total reuses.
    /// Its gap and active threshold come from <see cref="AppSettings.Session"/> when the host is built.
    /// </summary>
    public PlaySession PlaySession { get; }

    /// <summary>This session's earnings and outgoings by cause, and the credits-per-hour figures.</summary>
    public SessionLedger Ledger { get; }

    /// <summary>Exploration: every body known in the current system, valued for cartography and exobiology.</summary>
    public SystemSurveyTracker Exploration { get; }

    /// <summary>Discovery marks (unknown / partly known / known) for the next systems on the nav route and the plotted route.</summary>
    public RouteDiscoveryLookahead RouteLookahead { get; }

    /// <summary>This session's first discoveries, first mapped bodies and first footfalls.</summary>
    public ExplorationSessionTally ExplorationSession { get; }

    /// <summary>
    /// This session's estimated scan and mapping value (overall and in the current system), jumps,
    /// distance and systems visited, and the facts about the body last scanned or approached.
    /// </summary>
    public ExplorationTracker ExplorationProgress { get; }

    /// <summary>
    /// Region surveys (a sphere around a system, or one boxel): which systems are visited or fully scanned,
    /// what remains and the nearest one still to do. Saved beside the settings only when settings are
    /// supplied (never by the CLI); systems are listed by Spansh, offline samples in developer mode.
    /// </summary>
    public Survey.RegionSurveyService Surveys { get; }

    /// <summary>Missions held, the stacks they form against a common target, and pending hand-ins.</summary>
    public MissionTracker Missions { get; }

    /// <summary>
    /// Ram Tah's missions (active and recently ended), what they need against the inventory, and where
    /// Guardian sites and obelisk data were found on the commander's own visits.
    /// </summary>
    public RamTah.RamTahTracker RamTah { get; }

    /// <summary>Active Community Goals the commander has seen or joined: tier, contribution and time remaining.</summary>
    public CommunityGoalTracker CommunityGoals { get; }

    /// <summary>Pilot rank standing and progress across the five tracked ladders.</summary>
    public RankTracker Ranks { get; }

    /// <summary>Powerplay merits this session and this weekly cycle, by activity.</summary>
    public Powerplay.PowerplayTracker Powerplay { get; }

    /// <summary>Bounties and fines on the commander, per faction, from every journal on disk.</summary>
    public Crime.CrimeTracker Crime { get; }
    /// <summary>Lifetime statistics from the login <c>Statistics</c> snapshot: wealth, time played, earnings.</summary>
    public Statistics.StatisticsTracker Statistics { get; }

    /// <summary>Prospected-asteroid history for the current mining session.</summary>
    public MiningTracker Mining { get; }

    /// <summary>
    /// Minor factions in the current system: influence, states and trend from the journal, enriched from
    /// EliteBGS when the commander opts in (<see cref="AppSettings.EliteBgs"/>).
    /// </summary>
    public FactionInfluenceTracker Factions { get; }

    /// <summary>
    /// The latest loadout of every ship the commander has flown, and where the stored ones are, for the
    /// Ship card's export. Saved beside the settings only when settings are supplied (never by the CLI).
    /// </summary>
    public Ship.FleetLoadoutCache Fleet { get; }

    /// <summary>The low-ammunition warning while docked.</summary>
    public Ship.AmmoTracker Ammo { get; }

    /// <summary>Whether the app should now close because the commander quit the game.</summary>
    public GameExitMonitor GameExit { get; }

    /// <summary>
    /// Publishes the commander's state to their Twitch extension for viewers. Null unless the
    /// commander has logged in to Twitch <em>and</em> switched the stream card on — see
    /// <c>AppSettings.Twitch</c>. The UI subscribes to it for the "last published" status line.
    /// </summary>
    public TwitchStreamCardService? TwitchCard { get; }

    /// <summary>
    /// Turns fuel-low, scan-complete, shopping-list-acquired and known-mining-spot moments into spoken callouts. Never
    /// speaks itself — the UI layer (or CLI) listens to <see cref="VoiceCalloutTracker.CalloutRaised"/>
    /// and hands the text to an <see cref="IVoice"/>.
    /// </summary>
    public VoiceCalloutTracker VoiceCallouts { get; }

    /// <summary>Cross-station "best price nearby" lookups. Backed by Spansh; swappable via <see cref="ITradeSearch"/>.</summary>
    public ITradeSearch Trade { get; }

    /// <summary>
    /// Multi-leg trade route planning: the most profitable chain of buy-here-sell-there legs from a station.
    /// Backed by Spansh's trade router; swappable via <see cref="ITradeRouter"/>.
    /// </summary>
    public ITradeRouter TradeRoutes { get; }

    /// <summary>
    /// Galactic-mean-price estimates for commodities the game itself won't quote one for (fleet carrier
    /// buy/sell orders report <c>MeanPrice: 0</c>). Backed by Spansh station listings, averaged; see
    /// <see cref="Market.CommodityMeanPriceEstimator"/>.
    /// </summary>
    public CommodityMeanPriceEstimator CommodityMeanPrices { get; }

    /// <summary>Long-distance route plotting (neutron highway). Backed by Spansh; swappable via <see cref="IRoutePlotter"/>.</summary>
    public IRoutePlotter Routes { get; }

    /// <summary>
    /// "Nearest Earth-like / ammonia world" lookups for the Route card's body finder. Backed by Spansh;
    /// swappable via <see cref="IBodyFinder"/>.
    /// </summary>
    public IBodyFinder BodyFinder { get; }

    /// <summary>
    /// "Where is the nearest station with X" lookups: material traders, shipyards, Vista Genomics.
    /// Backed by Spansh; swappable via <see cref="IStationServiceFinder"/>.
    /// </summary>
    public IStationServiceFinder StationServices { get; }

    /// <summary>System position / nearby lookups. Backed by EDSM; swappable via <see cref="ISystemLookup"/>.</summary>
    public ISystemLookup Navigation { get; }

    /// <summary>In-universe news. Backed by the Galnet feed; swappable via <see cref="INewsFeed"/>.</summary>
    public INewsFeed News { get; }

    /// <summary>Which Galnet articles this commander has already opened, for the "new since last open" badge.</summary>
    public NewsReadTracker NewsRead { get; }

    /// <summary>
    /// The shared, multi-commander view of a construction project. Backed by Raven Colonial;
    /// swappable via <see cref="ISharedProjectLookup"/>.
    /// </summary>
    public ISharedProjectLookup SharedProjects { get; }

    public string? JournalDirectory { get; }
    public bool JournalFound => JournalDirectory is not null;

    /// <param name="journalDir">Journal folder, or null to auto-detect.</param>
    /// <param name="settings">
    /// When supplied, wires the EDDN/Inara data reporters (still gated on their per-service opt-in).
    /// The CLI passes null, so its replay-only runs never transmit.
    /// </param>
    /// <param name="reportingSuppressed">
    /// Optional live predicate; while it returns true the reporters go silent. The app wires this to
    /// developer mode so fabricated events never reach EDDN or Inara.
    /// </param>
    /// <param name="twitchCleanup">
    /// Where a stream-card clear the EBS did not acknowledge (the game exited, the app is closing) is
    /// queued for retry. Null on hosts that have no such queue.
    /// </param>
    /// <param name="sharedProjects">
    /// Replaces the Raven Colonial-backed <see cref="SharedProjects"/> (tests use this to stay offline).
    /// Null for the real service, which developer mode swaps for an offline sample.
    /// </param>
    /// <remarks>
    /// The radio player (<see cref="Nexus.Core.Radio.RadioPlayerService"/>) is deliberately not part of the
    /// host: it isn't journal-driven, and the host is rebuilt on "reset to live" / leaving developer
    /// mode, which must not interrupt the music. The app owns it for its whole lifetime instead.
    /// </remarks>
    public EngineHost(
        string? journalDir = null,
        AppSettings? settings = null,
        Func<bool>? reportingSuppressed = null,
        EbsCleanupQueue? twitchCleanup = null,
        ISharedProjectLookup? sharedProjects = null)
    {
        JournalDirectory = journalDir ?? JournalPaths.Resolve();
        // Before every other subscriber: see StateTracker on how a commander switch is ordered.
        _tracker = new StateTracker(Bus, State);
        // What other people see waits, after a switch, until the new commander's own data is in.
        bool PublishingHeld() => reportingSuppressed?.Invoke() == true || !State.IsWarm;
        Colonisation = new ColonisationTracker(Bus, State);
        // Remembers construction projects between sessions. Wired only with settings (so the CLI's
        // replay never writes) and silent while developer mode fabricates projects.
        if (settings is not null)
            _colonisationProjects = new ColonisationProjectPersistence(
                Bus, State, Colonisation,
                new ColonisationProjectStore(Path.GetDirectoryName(SettingsStore.DefaultPath())!),
                reportingSuppressed);
        CarrierCargo = new CarrierCargoTracker(Bus, State);
        CarrierOrders = new Holdings.CarrierOrdersTracker(Bus, State);
        CarrierBar = new Holdings.CarrierBarTracker(Bus, State);
        // After the StateTracker, which adopts the own carrier's id from the same CarrierStats first.
        CarrierFinance = new Carrier.CarrierFinanceTracker(Bus, State);
        CarrierRoute = new Carrier.CarrierRouteProgress(Bus, State);
        OnFootHoldings = new Holdings.OnFootHoldingsTracker(Bus);
        Market = new MarketTracker(Bus, State);
        Engineering = new EngineeringTracker(Bus);
        Exobiology = new ExobiologyTracker(Bus, State);
        // After the StateTracker, so the surface position it reads is already current. Saved only with
        // settings (the CLI never writes) and silent while developer mode fabricates samples.
        SampleSites = new SampleSiteTracker(
            Bus, State,
            settings is null ? null : new SampleSiteStore(Path.GetDirectoryName(SettingsStore.DefaultPath())!),
            reportingSuppressed);
        // Same rules as the sample sites: after the StateTracker, saved only with settings, silent in developer mode.
        GroundTargets = new Surface.GroundTargetTracker(
            Bus, State,
            settings is null ? null : new Surface.GroundTargetStore(Path.GetDirectoryName(SettingsStore.DefaultPath())!),
            reportingSuppressed,
            settings is null ? null : () => settings.GroundTargets.ArrivalRadiusMetres);
        // After the StateTracker for the same reason. Qualified: the property name matches the namespace.
        this.SiteSurveys = new SiteSurveys.SiteSurveyService(
            Bus, State,
            settings is null ? null : new SiteSurveys.SiteSurveyStore(Path.GetDirectoryName(SettingsStore.DefaultPath())!),
            reportingSuppressed);
        PlaySession = new PlaySession(Bus, settings?.Session.ToOptions());
        // After Exobiology: the ledger reads each Vista Genomics sale off the tracker once it has handled it.
        Ledger = new SessionLedger(Bus, PlaySession, Exobiology, State);
        // Qualified: the property name matches the EDNexus.Core.Missions namespace, which otherwise
        // wins the bare-name lookup from inside EDNexus.Core.
        this.Missions = new MissionTracker(Bus);
        // After the StateTracker, so the inventory and surface position it reads are already current.
        // Qualified: the property name matches the EDNexus.Core.RamTah namespace.
        this.RamTah = new RamTah.RamTahTracker(Bus, State, reportingSuppressed);
        // Qualified for the same reason: CommunityGoals matches the EDNexus.Core.CommunityGoals
        // namespace.
        this.CommunityGoals = new CommunityGoalTracker(Bus);
        Ranks = new RankTracker(Bus);
        // Qualified: the property name matches the EDNexus.Core.Powerplay namespace.
        this.Powerplay = new Powerplay.PowerplayTracker(Bus);
        // Qualified: the property name matches the EDNexus.Core.Crime namespace.
        this.Crime = new Crime.CrimeTracker(Bus, PlaySession);
        // Qualified: the property name matches the EDNexus.Core.Statistics namespace.
        this.Statistics = new Statistics.StatisticsTracker(Bus);
        Mining = new MiningTracker(Bus);
        Fleet = new Ship.FleetLoadoutCache(
            Bus,
            settings is null ? null : new Ship.FleetLoadoutStore(Path.GetDirectoryName(SettingsStore.DefaultPath())!),
            reportingSuppressed);
        // Never due without settings: the CLI has nothing to close.
        GameExit = new GameExitMonitor(Bus, () => settings?.CloseWhenGameExits == true, reportingSuppressed);

        // Wired after Exobiology/Colonisation so their trackers have already folded the same event
        // into their own state by the time this one's handler for it runs (see VoiceCalloutTracker's
        // remarks on ScanOrganic subscription order).
        VoiceCallouts = new VoiceCalloutTracker(Bus, State, Exobiology, Colonisation);
        VoiceCallouts.AttachGroundTargets(GroundTargets);
        Ammo = new Ship.AmmoTracker(Bus);
        VoiceCallouts.AttachAmmo(Ammo);
        // After StateTracker and Colonisation, so state and the shopping list are current when it reads them.
        Modes = new Modes.ModeDetector(Bus, State, IsColonisationNeed);
        if (settings is not null) Modes.ReturnDelay = TimeSpan.FromSeconds(Math.Max(5, settings.Modes.ReturnDelaySeconds));
        VoiceCallouts.AttachCarrierFinance(CarrierFinance,
            () => settings?.Carrier.LowBalanceWeeks ?? CarrierSettings.DefaultLowBalanceWeeks);
        if (settings is not null)
        {
            // Reads the spot list by reference: the UI thread replaces it wholesale when recording.
            VoiceCallouts.KnownMiningSpotsIn = (address, name) => settings.Mining.AnnounceKnownSpots
                ? MiningSpotBook.WorthMiningIn(settings.Mining.KnownSpots, address, name, settings.Mining.MinValueThreshold)
                : Array.Empty<KnownMiningSpot>();
        }

        // Shared client for outbound trade lookups. The EDDN/Inara reporters own their own client
        // inside ReporterHost, so this one is dedicated to the read-side (Spansh) queries.
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("EDNexus", ResolveVersion()));
        var cacheRoot = Path.Combine(Path.GetDirectoryName(SettingsStore.DefaultPath())!, "cache");
        var version = ResolveVersion();
        var spansh = new SpanshClient(new SpanshClientOptions { SoftwareName = "EDNexus", SoftwareVersion = version }, _http);

        // Market prices go stale quickly (6 h); plotted routes and system positions are effectively
        // static, so they can be cached far longer.
        Trade = new SpanshTradeSearch(spansh, new DiskResponseCache(Path.Combine(cacheRoot, "trade"), TimeSpan.FromHours(6)));
        // A trade route chains several markets' prices, so it goes stale faster than any one quote: keep it
        // only long enough that replotting the same request (or reopening the app) is instant.
        TradeRoutes = new SpanshTradeRouter(spansh, new DiskResponseCache(Path.Combine(cacheRoot, "trade-routes"), TimeSpan.FromMinutes(30)));

        // A commodity's galactic mean is a fixed constant Frontier never redefines outside a balance
        // patch, so this cache is deliberately long-lived — it exists to average in a few more real
        // stations over time, not to track drift the way the trade-finder's live quotes need to.
        CommodityMeanPrices = new CommodityMeanPriceEstimator(
            new SpanshTradeSearch(spansh, new DiskResponseCache(Path.Combine(cacheRoot, "commodity-mean"), TimeSpan.FromDays(3))));
        Routes = new SpanshRoutePlotter(spansh, new DiskResponseCache(Path.Combine(cacheRoot, "routes"), TimeSpan.FromDays(30)));
        // Bodies don't move; a new discovery near the commander is the only thing a long TTL could miss.
        BodyFinder = new SpanshBodyFinder(spansh, new DiskResponseCache(Path.Combine(cacheRoot, "bodies"), TimeSpan.FromDays(7)));
        // Station services change far more slowly than prices (a port keeps its shipyard between
        // sessions), so this cache can be long-lived without going stale in any way that matters.
        StationServices = new SpanshStationServiceFinder(
            spansh, new DiskResponseCache(Path.Combine(cacheRoot, "services"), TimeSpan.FromDays(7)));
        // Bodies other commanders reported in the current system. Wired only with settings, so the
        // CLI's replay never transmits; never sent to Spansh while developer mode fabricates systems; and it reads
        // the opt-out live, so switching it off in Settings applies at the next arrival.
        // In developer mode an offline sample answers instead (nothing is sent), so the card's
        // pre-scan badges can be exercised without the game.
        bool DevMode() => reportingSuppressed?.Invoke() == true;
        bool OnlineLookups() => settings is not null && (DevMode() ? Dev.FeatureFlags.DeveloperTools : settings.Exploration.LookupSystemBodies);
        Exploration = new SystemSurveyTracker(
            Bus,
            settings is null ? null : new Dev.DevSwitchingBodySource(
                new SpanshSystemBodySource(spansh, new DiskResponseCache(Path.Combine(cacheRoot, "system-bodies"), TimeSpan.FromDays(1))),
                new Dev.SampleSystemBodySource(), DevMode),
            OnlineLookups,
            ct: _cts.Token);

        // Marks the next systems on the nav route and the plotted route as unknown / partly known /
        // known. Same wiring rules as the body lookup: settings only (the CLI wires its own), the same
        // opt-out read live, offline samples in developer mode. Known systems are cached for a day,
        // unknown ones for an hour (someone may report them soon); requests are spaced 2 s apart.
        RouteLookahead = new RouteDiscoveryLookahead(
            Bus,
            settings is null ? null : new Dev.DevSwitchingDiscoverySource(
                new SpanshSystemDiscoverySource(
                    spansh,
                    new DiskResponseCache(Path.Combine(cacheRoot, "system-discovery"), TimeSpan.FromDays(1)),
                    new DiskResponseCache(Path.Combine(cacheRoot, "system-discovery-unknown"), TimeSpan.FromHours(1))),
                new Dev.SampleSystemDiscoverySource(), DevMode),
            OnlineLookups,
            ct: _cts.Token);
        ExplorationSession = new ExplorationSessionTally(Bus);
        ExplorationProgress = new ExplorationTracker(Bus, PlaySession);

        // Faction influence: the journal always; EliteBGS only with settings (so the CLI's replay never
        // transmits), only while the opt-in is on (read live, and again by the client before each
        // request), and from an offline sample in developer mode. Its client keeps its own short
        // in-memory cache and backs off when rate-limited.
        Factions = new FactionInfluenceTracker(
            Bus,
            settings is null ? null : new Dev.DevSwitchingFactionInfluenceSource(
                new EliteBgsFactionSource(_eliteBgs = new EliteBgsClient(
                    new EliteBgsClientOptions
                    {
                        SoftwareName = "EDNexus",
                        SoftwareVersion = version,
                        IsEnabled = () => settings.EliteBgs.Enabled && !DevMode(),
                    },
                    _http)),
                new Dev.SampleFactionInfluenceSource(), DevMode),
            () => settings is not null && (DevMode() ? Dev.FeatureFlags.DeveloperTools : settings.EliteBgs.Enabled),
            ct: _cts.Token);

        // A region listing changes only as new systems are discovered, so a week-long cache is plenty;
        // it only saves re-asking when the same survey is created again. Nothing is listed without
        // settings (the CLI wires its own), and developer mode answers from an offline sample.
        Surveys = new Survey.RegionSurveyService(
            Bus,
            settings is null ? null : new Dev.DevSwitchingRegionSource(
                new Survey.SpanshRegionSystemSource(spansh, new DiskResponseCache(Path.Combine(cacheRoot, "survey-regions"), TimeSpan.FromDays(7))),
                new Dev.SampleRegionSystemSource(), DevMode),
            settings is null ? null : new Survey.RegionSurveyStore(Path.GetDirectoryName(SettingsStore.DefaultPath())!),
            suppressed: DevMode,
            journalDirectory: JournalDirectory);

        Navigation = new EdsmSystemLookup(
            new EdsmClient(new EdsmClientOptions { SoftwareName = "EDNexus", SoftwareVersion = version }, _http),
            new DiskResponseCache(Path.Combine(cacheRoot, "systems"), TimeSpan.FromDays(30)));

        // Galnet publishes a few times a week, so an hour-long TTL is already far more current than
        // the source — and it keeps a dashboard that reopens all day off Frontier's site.
        News = new GalnetNewsFeed(
            new GalnetClient(new GalnetClientOptions { SoftwareName = "EDNexus", SoftwareVersion = version }, _http),
            new DiskResponseCache(Path.Combine(cacheRoot, "galnet"), TimeSpan.FromHours(1)));
        NewsRead = new NewsReadTracker();

        // Read-only: squadmates deliver while you fly, so this one is never cached.
        var raven = new RavenColonialClient(
            new RavenColonialClientOptions { SoftwareName = "EDNexus", SoftwareVersion = version }, _http);
        // Developer mode answers from an offline sample, so fabricated depots and pasted test ids never
        // reach the real tracker.
        SharedProjects = sharedProjects ?? new Dev.DevSwitchingSharedProjectLookup(
            new RavenColonialProjectLookup(raven), new Dev.SampleSharedProjectLookup(), DevMode);

        // The only write to Raven Colonial: the commander's own deliveries, and only when they opt in.
        // Like the reporters it is wired only when settings exist (so the CLI's replay never transmits),
        // reads its switches live, and goes silent while developer mode fabricates events. Both toggles
        // gate it because both talk to the same service.
        if (settings is not null)
        {
            _ravenContributions = new RavenContributionSync(
                Bus, State, new RavenColonialContributor(raven),
                isEnabled: () => settings.Colonisation.ShareDeliveries && settings.Colonisation.SharedProjectLookup,
                isSuppressed: reportingSuppressed);

            // The commander's own carrier cargo, with the same wiring rules: settings only, switches read
            // live, silent in developer mode. It is authenticated, so the key is read live too.
            // The API key rides in a custom header, which the default handler would carry to another host
            // on a cross-host redirect, so this traffic gets its own client that never follows one.
            _carrierHttp = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
            {
                Timeout = TimeSpan.FromSeconds(20),
            };
            _carrierHttp.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("EDNexus", ResolveVersion()));
            var ravenCarriers = new RavenColonialClient(
                new RavenColonialClientOptions { SoftwareName = "EDNexus", SoftwareVersion = version }, _carrierHttp);
            _ravenCarrierCargo = new RavenCarrierCargoSync(
                Bus, State, new RavenColonialCarrierCargo(ravenCarriers, () => settings.Colonisation.RavenApiKey),
                isEnabled: () => settings.Colonisation.CarrierSharingActive,
                onFault: fault => OnCarrierShareFault(settings, fault),
                isSuppressed: reportingSuppressed);
        }

        if (settings is not null)
        {
            // Every EDDN/Inara upload attempt is recorded here for troubleshooting and validation.
            var dataDir = Path.GetDirectoryName(SettingsStore.DefaultPath())!;
            var log = new FileReportingLog(Path.Combine(dataDir, "logs", "reporting.log"));
            // Remembers how far the journal has been handled, so events logged while EDNexus was closed
            // (an update installing, or months away) still reach EDDN on the next start. First run: from now.
            var catchUp = new EddnCatchUp(Path.Combine(dataDir, "eddn-catchup.txt"));
            _reporters = new ReporterHost(Bus, settings, ResolveVersion(), IsDevelopmentBuild, reportingSuppressed, log, catchUp);
        }

        // Discord Rich Presence: a local IPC integration to the commander's own Discord client, which
        // then shows it on their profile. Like the reporters above it's opt-in via AppSettings (off by
        // default), and — same as EDDN/Inara — the CLI's replay-only runs (settings: null) never
        // activate it. The
        // controller exists whenever settings do, so the Settings window can switch it on/off live.
        if (settings is not null)
        {
            var discord = settings.Discord;
            _discordPresence = new DiscordPresenceController(State, () =>
            {
                try { return new DiscordRpcClientAdapter(DiscordPresenceService.ResolveApplicationId(discord.ApplicationId)); }
                catch (Exception ex) { Failures.Report("Discord status: start", ex); return NoOpDiscordRpcClient.Instance; }   // unsupported platform, etc.
            }, PublishingHeld, creditsPerHour: () => Ledger.InProgressNetPerHour);
            _discordPresence.Apply(discord);
            // Only shown when the commander opted in (DiscordSettings.ShowSessionEarnings); the throttle
            // still bounds how often it is sent.
            Ledger.Changed += () => _discordPresence?.Refresh();
        }

        // Twitch stream card: publishes the sections the broadcaster opted into to their extension,
        // via the EBS. Built whenever the app supplies settings, and idle until the commander both
        // logs in and switches the card on — the token callback below returns null until then, so
        // logging in mid-session starts it without a restart. Like the reporters and Discord above it
        // goes silent while developer mode is feeding the bus fabricated events, so sample data never
        // reaches a live audience.
        if (settings is not null)
        {
            var twitch = settings.Twitch;
            // Its own client: the shared _http above carries a 20s timeout tuned for Spansh/EDSM
            // lookups, where a stream card that cannot publish in a few seconds is already stale.
            _twitchCardClient = new StreamStateApiClient();
            TwitchCard = _twitchCard = new TwitchStreamCardService(
                State,
                new StreamCardSources(Ranks, Exobiology, Mining, this.Missions, Ledger),
                _twitchCardClient,
                // Live callbacks throughout, so a change made in Settings → Twitch takes effect on
                // the next publish rather than the next launch.
                updateStateEndpoint: () => new TwitchOAuthOptions { EbsBaseUrl = twitch.EbsBaseUrl }.UpdateStateEndpoint,
                token: () => twitch.StreamCardEnabled ? twitch.Token : null,
                visibility: () => twitch.Card.ToVisibility(),
                isSuppressed: PublishingHeld,
                cleanup: twitchCleanup);
            State.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(CommanderState.IsWarm) && State.IsWarm) _twitchCard.NotifySourcesChanged();
            };

            // The card is a live picture: it comes down when the game exits and goes back up when a
            // session starts. Fabricated developer-mode events say nothing about the real game.
            Bus.Subscribe("Shutdown", _ => { if (reportingSuppressed?.Invoke() != true) _twitchCard.GameExited(); });
            Bus.Subscribe("Fileheader", _ => { if (reportingSuppressed?.Invoke() != true) _twitchCard.GameStarted(); });
            Bus.Subscribe("LoadGame", _ => { if (reportingSuppressed?.Invoke() != true) _twitchCard.GameStarted(); });
            // Session earnings are off the card unless the broadcaster opted in; the mapper checks.
            Ledger.Changed += () => _twitchCard.NotifySourcesChanged();
        }

        if (JournalDirectory is not null)
        {
            _watcher = new JournalWatcher(JournalDirectory, Bus);
            VoiceCallouts.AttachWatcher(_watcher);
        }
    }

    /// <summary>
    /// Takes the Twitch stream card off the air as the app closes, waiting at most
    /// <paramref name="timeout"/>. Separate from <see cref="Dispose"/>, which also runs when the
    /// engine is merely rebuilt (leaving developer mode, "reset to live") and must not blank the card.
    /// </summary>
    /// <returns>True when the card is off the air, or there was nothing to clear.</returns>
    public bool TakeTwitchCardOffAirForExit(TimeSpan timeout) => _twitchCard?.TakeOffAirForExit(timeout) ?? true;

    /// <summary>
    /// Re-apply the commander's Discord Rich Presence settings to the live integration: connects or
    /// disconnects to match <see cref="DiscordSettings.Enabled"/> and pushes privacy changes straight
    /// away. A no-op on hosts built without settings (the CLI).
    /// </summary>
    public void ApplyDiscordSettings(DiscordSettings settings) => _discordPresence?.Apply(settings);

    /// <summary>
    /// Re-check the reporting-suppressed predicate for Discord presence, so switching developer mode on
    /// clears the commander's real presence immediately instead of on the next state change.
    /// </summary>
    public void RefreshDiscordPresence() => _discordPresence?.Refresh();

    /// <summary>
    /// Re-check the reporting-suppressed predicate for EDDN and Inara, so switching developer mode on stops
    /// what is queued or under way immediately instead of at the next send.
    /// </summary>
    public void RefreshReporting() => _reporters?.OnConsentChanged();

    /// <summary>The Inara reporter, or null when this host has no reporting (the CLI's replay).</summary>
    public EDNexus.Core.Reporting.InaraBridge? Inara => _reporters?.Inara;

    /// <summary>Guards the hand-off from replay to watching against <see cref="Dispose"/> (see <see cref="BeginWatching"/>).</summary>
    private readonly object _lifecycle = new();
    private bool _disposedFlag;

    /// <summary>Warm state from the latest journal, then watch live on a background task.</summary>
    public void Start()
    {
        if (_watcher is null) return;
        ReplayHistory(_watcher);
        BeginWatching(_watcher);
    }

    /// <summary>
    /// Like <see cref="Start"/>, but runs the (potentially long) journal replay on a worker thread so
    /// a UI-thread caller isn't blocked while a large journal is parsed.
    /// </summary>
    public async Task StartAsync()
    {
        if (_watcher is null) return;
        var watcher = _watcher;
        await Task.Run(() => ReplayHistory(watcher)).ConfigureAwait(false);
        BeginWatching(_watcher);
    }

    /// <summary>
    /// The start-up replay: the fleet cache, the crime tally and the Ram Tah history from every journal on disk, and earlier
    /// journals from this Powerplay cycle, first (the replay itself only covers the newest file), then
    /// the newest journal.
    /// </summary>
    private void ReplayHistory(JournalWatcher watcher)
    {
        SweepFleetHistory();
        if (JournalDirectory is not null) this.Powerplay.LoadCycleHistory(JournalDirectory);
        if (JournalDirectory is not null) this.Crime.LoadHistory(JournalDirectory);
        if (JournalDirectory is not null) LoadRamTahHistory(JournalDirectory);
        watcher.Replay();
    }

    /// <summary>
    /// Fill the fleet cache from every journal on disk (the replay reads only the latest), so ships not
    /// flown this session can still be exported. A failure here must not stop the engine starting.
    /// </summary>
    private void SweepFleetHistory()
    {
        if (JournalDirectory is null) return;
        try { Fleet.SweepHistory(JournalDirectory, _cts.Token); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Failures.Report("Fleet: read journal history", ex); }
    }

    /// <summary>
    /// Ram Tah missions and Guardian sites from every journal on disk. A failure here must not stop the
    /// engine starting.
    /// </summary>
    private void LoadRamTahHistory(string journalDir)
    {
        try { this.RamTah.LoadHistory(journalDir, _cts.Token); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Failures.Report("Ram Tah: read journal history", ex); }
    }

    private void BeginWatching(JournalWatcher watcher)
    {
        // Shares the gate with Dispose: a replay that outlives the host (a rebuild disposing it while
        // StartAsync is still replaying) must not go on to start a watcher over a cancelled/disposed
        // token source. The replay itself is deliberately outside the gate so Dispose never waits on it.
        lock (_lifecycle)
        {
            if (_disposedFlag) return;
            // The replay has just shown where the journal stands: send EDDN what was logged while closed.
            if (JournalDirectory is not null) _reporters?.StartEddnBackfill(JournalDirectory);
            StartWatching(watcher, _cts.Token);
            Modes.Start();
        }
    }

    /// <summary>Whether a commodity (journal symbol) is still needed by an open colonisation project.</summary>
    private bool IsColonisationNeed(string symbol)
    {
        var key = CommodityName.Canonicalize(symbol);
        return key.Length > 0 && Colonisation.Combined.Any(c => c.Remaining > 0 && c.Symbol == key);
    }

    private void StartWatching(JournalWatcher watcher, CancellationToken ct)
    {
        // Now that the commander picture is warm, put it in front of viewers. The card service is
        // built in the constructor, before any of this has happened, so it deliberately publishes
        // nothing until asked.
        _twitchCard?.RequestPublish();

        // The replay never looks systems up (one request per historical jump would be absurd); the
        // system the commander is sitting in now is worth one.
        Exploration.RequestLookup();
        RouteLookahead.RequestLookups();
        Factions.RequestLookup();

        watcher.Error += OnWatcherError;
        // The watcher catches its own per-tick failures, so this fires only if the loop itself dies.
        // Observing the task keeps that from being swallowed silently while the UI says "Watching".
        _runTask = Task.Run(() => watcher.RunAsync(ct));
        _runTask.ContinueWith(
            t => OnWatcherError(t.Exception!.GetBaseException()),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>
    /// Raised, on a background thread, when carrier cargo sharing stopped itself (Raven Colonial refused
    /// the API key, or another tool is reporting the same carrier). By the time it fires the setting is
    /// already off in memory; the app persists that and tells the commander.
    /// </summary>
    public event Action<CarrierShareFault>? CarrierShareFaulted;

    private void OnCarrierShareFault(AppSettings settings, CarrierShareFault fault)
    {
        // First, and before anything can throw: this is what actually stops the sending.
        settings.Colonisation.ShareCarrierCargo = false;
        System.Diagnostics.Trace.TraceWarning($"Raven Colonial: carrier cargo sharing switched off ({fault.Kind}).");
        CarrierShareFaulted?.Invoke(fault);
    }

    // An unexpected error in the watcher; its loop keeps running unless it died.
    private static void OnWatcherError(Exception ex) => Failures.Report("Journal: watch", ex);

    public void Dispose()
    {
        lock (_lifecycle)
        {
            if (_disposedFlag) return;
            _disposedFlag = true;
            _cts.Cancel();
        }
        try { _runTask?.Wait(TimeSpan.FromSeconds(2)); }
        catch (AggregateException) { /* cancellation */ }
        // Flush any queued reports before tearing down the shared HttpClient.
        try { _reporters?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException ex) { Failures.Report("Uploads: finish at exit", ex); /* best effort */ }
        _colonisationProjects?.Dispose();
        Modes.Dispose();
        Factions.Dispose();   // before _http goes: cancels any EliteBGS lookup in flight
        _eliteBgs?.Dispose();
        Fleet.Dispose();
        Surveys.Dispose();   // writes any pending progress
        this.SiteSurveys.Dispose();   // likewise
        _ravenContributions?.Dispose();   // before _http goes: cancels any delivery still in flight
        _ravenCarrierCargo?.Dispose();   // before its client goes, like the deliveries above
        _discordPresence?.Dispose();
        _twitchCard?.Dispose();
        _twitchCardClient?.Dispose();
        _cts.Dispose();
        _carrierHttp?.Dispose();
        _http.Dispose();
    }

    private static string ResolveVersion()
    {
        var asm = Assembly.GetEntryAssembly() ?? typeof(EngineHost).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var version = info ?? asm.GetName().Version?.ToString() ?? "0.0.0";
        var plus = version.IndexOf('+');   // strip any "+<gitsha>" build-metadata suffix
        return plus >= 0 ? version[..plus] : version;
    }

    private static bool IsDevelopmentBuild =>
#if DEBUG
        true;
#else
        false;
#endif
}
