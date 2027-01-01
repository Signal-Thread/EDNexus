using System.Globalization;
using EDNexus.Cli;
using EDNexus.Plugins.Hosting;
using EDNexus.Core.Colonisation;
using EDNexus.Core.Crime;
using EDNexus.Core.Discord;
using EDNexus.Core.Engineering;
using EDNexus.Core.Exobio;
using EDNexus.Core.Exploration;
using EDNexus.Core.Factions;
using Nexus.Core.Telemetry;
using SignalThread.Elite.Journal;
using EDNexus.Core.Market;
using EDNexus.Core.Materials;
using EDNexus.Core.Overlay;
using EDNexus.Core.Powerplay;
using EDNexus.Core.Settings;
using EDNexus.Core.ShoppingList;
using EDNexus.Core.Ranks;
using EDNexus.Core.Mining;
using EDNexus.Core.Missions;
using EDNexus.Core.Routes;
using EDNexus.Core.Session;
using EDNexus.Core.State;
using EDNexus.Core.Stations;
using EDNexus.Core.Trade;
using EDNexus.Core.Twitch;
using EDNexus.Core.Voice;

// EDNexus.Cli — a headless harness for the journal engine.
//   (no args)   resolve the journal folder, replay to warm state, then watch live.
//   --once      replay + print final state, then exit (handy for validation / CI).
//   --dir <p>   use a specific journal directory instead of auto-detecting.
//   --plan <blueprint-id> [grade] [rolls]
//               cost an engineering roll against the live inventory and print the shopping list.
//               With no blueprint id, lists what can be planned.
//   --lookup-system
//               also look the current system's bodies up on Spansh after the replay (the one network
//               request the harness makes, and only when asked) and print them in the Exploration section.
//   --lookahead also look the next systems on the in-game nav route up on Spansh (one batched request,
//               cached on disk) and print their discovery marks. Without it the section says it is offline.
//   --elitebgs  also look the current system's factions up on EliteBGS after the replay (one request,
//               in-memory cache only) and merge them into the Factions section. Without it the section is
//               journal-only and the harness sends nothing.
//   --services  after the replay, ask Spansh for the nearest station offering each catalogued service
//               (each flavour of material trader / tech broker separately), measured from the current
//               system. Network requests, uncached, and only when asked.
//   --trade-route [hops] [hop-ly]
//               after the replay, ask Spansh's trade router for the most profitable route from the docked
//               station, using the ship's cargo rack, the credit balance and the ship's pad size (default
//               4 hops of at most 30 ly). Needs a journal that ends docked. Network, uncached, only when asked.
//   --explore-route <riches|exobio> [radius-ly] [min-value]
//               after the replay, plot a Road to Riches or exobiology route from the current system with the
//               ship's laden jump range (defaults: 25 ly radius, 100,000 cr minimum body value), printing each
//               stop's bodies and values. Network (one Spansh job), uncached, only when asked.
//   --nearest-body [earthlike|water|ammonia|hmc]
//               after the replay, ask Spansh for the nearest bodies of that type (default Earth-like) to the
//               current system. Network, uncached, only when asked.
//   --survey <centre system> <radius ly> | --survey-boxel <boxel or system name> [--survey-scan]
//               after the replay, list the region's systems on Spansh (network, uncached), fill the survey
//               from every journal on disk, and print its progress, the nearest system still to do and a
//               short visiting order. --survey-scan counts a system done only once fully scanned. Saved
//               surveys from the app are always printed (read-only; the harness never writes them).
//   --twitch-card [--show-credits]
//               print the StreamCardSnapshot the Twitch extension would show viewers, exactly as
//               it goes on the wire. Credits are withheld unless --show-credits is passed, matching
//               the app's own default. Implies --once.
//   --plugins   load installed plugins (EDNEXUS_PLUGINS_DIR or the default plugins folder) before the
//               replay, then print a per-plugin summary. Honours the app's consent read-only: a plugin
//               runs only with a grant made in the app for exactly these files, with the granted
//               capabilities, and plugins disabled in the app are skipped (settings.json is never
//               written). UI registrations are counted, not rendered; storage is the real sandboxed
//               backend, but under a scratch data root removed on exit, not the app's
//               <plugins folder>/<id>/data. Runs approved plugin code in-process against the real journal.
//   --plugin <folder>
//               as --plugins, but load only that one plugin folder (copied to a temp folder first,
//               so siblings are never scanned; storage goes to that copy). Not combinable with --plugins.
//   --trust-plugins
//               with --plugins/--plugin/--plugins-strict: grant every capability each plugin declares
//               and ignore the app's grants and disabled flags (plugin development, CI). A warning is
//               written before any plugin code runs. Only use plugins you trust.
//   --plugins-real-data
//               with --plugins/--plugins-strict: give storage the real <plugins folder>/<id>/data the
//               app's copy uses, instead of a scratch root. Not with --plugin <folder>.
//   --powerplay-at <utc time>
//               evaluate the Powerplay cycle as of that time instead of now (e.g. 2026-10-20T00:00Z), so a
//               past cycle's merits-by-activity can be checked against old journals.
//   --plugins-strict
//               as --plugins, and exit 1 if any plugin is not Loaded, any handler/log error occurred,
//               the event drain timed out, or a plugin failed to unload cleanly (for CI). May also be
//               combined with --plugin <folder>.
// Exit status: 0 ok; 1 journal not found or (strict) plugin problems; 2 usage error or the plugin
// harness could not start.

if (args.Contains("--sc"))
{
    // The Star Citizen harness moved out of the Elite Dangerous CLI (#409), and later out of this repository.
    Console.Error.WriteLine("Star Citizen mode moved: its harness is OrbitOS.Cli in https://github.com/Signal-Thread/OrbitOS (same flags, --sc optional).");
    return 2;
}

// The app logs these to a file; here they belong next to the output they explain.
Failures.Reported += failure => Console.Error.WriteLine($"[{failure.Area}] {failure.Exception.GetType().Name}: {failure.Exception.Message}");
using var libraryFaults = LibraryFaultListener.Start();

string? dir = null;
string? planId = null;
var loadPlugins = false;
var pluginsStrict = false;
var trustPlugins = false;
var pluginsRealData = false;
string? pluginPath = null;
var usageErrors = new List<string>();
var planGrade = 5;
var planRolls = 1;
DateTimeOffset? powerplayAt = null;
string? ravenProject = null;
EDNexus.Core.Survey.SurveyRegion? surveyRegion = null;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--dir" && i + 1 < args.Length) dir = args[++i];
    else if (args[i] == "--plugins") loadPlugins = true;
    else if (args[i] == "--plugins-strict") { loadPlugins = true; pluginsStrict = true; }
    else if (args[i] == "--trust-plugins") trustPlugins = true;
    else if (args[i] == "--plugins-real-data") pluginsRealData = true;
    else if (args[i] == "--plugin")
    {
        if (i + 1 >= args.Length || args[i + 1].StartsWith("--")) usageErrors.Add("--plugin needs a plugin folder path.");
        else pluginPath = args[++i];
    }
    else if (args[i] == "--raven")
    {
        if (i + 1 >= args.Length || args[i + 1].StartsWith("--")) usageErrors.Add("--raven needs a Raven Colonial project link or build id.");
        else ravenProject = args[++i];
    }
    else if (args[i] == "--survey")
    {
        if (i + 2 < args.Length && double.TryParse(args[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out var radius) &&
            EDNexus.Core.Survey.SurveyRegion.Sphere(args[i + 1], radius) is { } sphere) { surveyRegion = sphere; i += 2; }
        else usageErrors.Add($"--survey needs a centre system and a radius in ly (up to {EDNexus.Core.Survey.SurveyRegion.MaxRadiusLy:0}), e.g. --survey Sol 20.");
    }
    else if (args[i] == "--survey-boxel")
    {
        if (i + 1 < args.Length && EDNexus.Core.Survey.BoxelName.TryParseBoxel(args[i + 1], out var boxel)) { surveyRegion = EDNexus.Core.Survey.SurveyRegion.ForBoxel(boxel); i++; }
        else usageErrors.Add("--survey-boxel needs a boxel or a procedurally named system, e.g. \"Synuefe XR-H d11\".");
    }
    else if (args[i] == "--powerplay-at")
    {
        if (i + 1 < args.Length && DateTimeOffset.TryParse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var at)) { powerplayAt = at; i++; }
        else usageErrors.Add("--powerplay-at needs a UTC time, e.g. 2026-10-20T00:00Z.");
    }
    else if (args[i] == "--plan")
    {
        planId = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "";
        if (i + 1 < args.Length && int.TryParse(args[i + 1], out var g)) { planGrade = g; i++; }
        if (i + 1 < args.Length && int.TryParse(args[i + 1], out var r)) { planRolls = r; i++; }
    }
}

// --twitch-card emits a payload meant to be piped into a file or a POST body, so its progress
// lines go to stderr — on stdout they would sit in front of the JSON and every parser would reject it.
var twitchCardOnly = args.Contains("--twitch-card");
var status = twitchCardOnly ? Console.Error : Console.Out;

var pluginsRequested = loadPlugins || pluginPath is not null;
if (pluginPath is not null && args.Contains("--plugins")) usageErrors.Add("--plugin <folder> and --plugins are mutually exclusive.");
if (twitchCardOnly && pluginsRequested) usageErrors.Add("--twitch-card does not load plugins; drop the --plugin* flag.");
if (trustPlugins && !pluginsRequested) usageErrors.Add("--trust-plugins needs --plugins, --plugins-strict or --plugin <folder>.");
if (pluginsRealData && !loadPlugins) usageErrors.Add("--plugins-real-data needs --plugins or --plugins-strict.");
if (pluginsRealData && pluginPath is not null) usageErrors.Add("--plugins-real-data does not apply to --plugin <folder> (its storage is the scratch copy).");
if (usageErrors.Count > 0)
{
    foreach (var e in usageErrors) Console.Error.WriteLine("Usage error: " + e);
    return 2;
}

EDNexus.Core.Journal.LegacyJournalFolder.Apply();
dir ??= JournalPaths.Resolve();
if (dir is null)
{
    Console.Error.WriteLine("Could not locate the Elite Dangerous journal folder.");
    Console.Error.WriteLine($"Set {JournalPaths.OverrideEnvVar} or pass --dir <path>.");
    return 1;
}

status.WriteLine($"Journal directory: {dir}");

var bus = new JournalEventBus();
var state = new CommanderState();
_ = new StateTracker(bus, state);
var colonisation = new ColonisationTracker(bus, state);
var carrierCargo = new CarrierCargoTracker(bus, state);
var carrierOrders = new EDNexus.Core.Holdings.CarrierOrdersTracker(bus, state);
var carrierFinance = new EDNexus.Core.Carrier.CarrierFinanceTracker(bus, state);
var carrierRoute = new EDNexus.Core.Carrier.CarrierRouteProgress(bus, state);
var market = new MarketTracker(bus, state);
var exobio = new ExobiologyTracker(bus, state);
var playSession = new PlaySession(bus);
var ledger = new SessionLedger(bus, playSession, exobio, state);
// Offline unless --lookup-system asks for the one Spansh request (uncached: this is for checking it).
using var lookupHttp = args.Contains("--lookup-system") ? new HttpClient { Timeout = TimeSpan.FromSeconds(20) } : null;
var exploration = new SystemSurveyTracker(
    bus,
    lookupHttp is null ? null : new SpanshSystemBodySource(new SignalThread.Elite.Spansh.SpanshClient(
        new SignalThread.Elite.Spansh.SpanshClientOptions { SoftwareName = "EDNexus.Cli", SoftwareVersion = "dev" }, lookupHttp)));
// Route lookahead: offline unless --lookahead asks for it; never during the replay itself.
var lookaheadOnline = args.Contains("--lookahead");
using var lookaheadHttp = lookaheadOnline ? new HttpClient { Timeout = TimeSpan.FromSeconds(20) } : null;
var cacheRoot = Path.Combine(Path.GetDirectoryName(SettingsStore.DefaultPath())!, "cache");
var lookahead = new RouteDiscoveryLookahead(
    bus,
    lookaheadHttp is null ? null : new SpanshSystemDiscoverySource(
        new SignalThread.Elite.Spansh.SpanshClient(
            new SignalThread.Elite.Spansh.SpanshClientOptions { SoftwareName = "EDNexus.Cli", SoftwareVersion = "dev" }, lookaheadHttp),
        new EDNexus.Core.Trade.DiskResponseCache(Path.Combine(cacheRoot, "system-discovery"), TimeSpan.FromDays(1)),
        new EDNexus.Core.Trade.DiskResponseCache(Path.Combine(cacheRoot, "system-discovery-unknown"), TimeSpan.FromHours(1))));
// Factions: journal-only unless --elitebgs asks for the one EliteBGS request (never during the replay).
var eliteBgsOnline = args.Contains("--elitebgs");
using var eliteBgsHttp = eliteBgsOnline ? new HttpClient { Timeout = TimeSpan.FromSeconds(45) } : null;
using var eliteBgsClient = eliteBgsHttp is null ? null : new SignalThread.Elite.EliteBgs.EliteBgsClient(
    new SignalThread.Elite.EliteBgs.EliteBgsClientOptions { SoftwareName = "EDNexus.Cli", SoftwareVersion = "dev" }, eliteBgsHttp);
using var factions = new FactionInfluenceTracker(
    bus, eliteBgsClient is null ? null : new EliteBgsFactionSource(eliteBgsClient), debounce: TimeSpan.Zero);
var explorationSession = new ExplorationSessionTally(bus);
var explorationProgress = new ExplorationTracker(bus, playSession);
var engineering = new EngineeringTracker(bus);
var ranks = new RankTracker(bus);
var crime = new CrimeTracker(bus, playSession);
var powerplay = new PowerplayTracker(bus, powerplayAt is { } ppAt ? new FixedTimeProvider(ppAt) : null);
var mining = new MiningTracker(bus);
var statistics = new EDNexus.Core.Statistics.StatisticsTracker(bus);
var missions = new MissionTracker(bus);
var ramTah = new EDNexus.Core.RamTah.RamTahTracker(bus, state);
var voiceCallouts = new VoiceCalloutTracker(bus, state, exobio, colonisation);
var ammo = new EDNexus.Core.Ship.AmmoTracker(bus);
voiceCallouts.AttachAmmo(ammo);
// Region surveys: in memory only (no store), online only when --survey/--survey-boxel asks.
using var surveyHttp = surveyRegion is not null ? new HttpClient { Timeout = TimeSpan.FromSeconds(30) } : null;
var surveys = new EDNexus.Core.Survey.RegionSurveyService(
    bus,
    surveyHttp is null ? null : new EDNexus.Core.Survey.SpanshRegionSystemSource(new SignalThread.Elite.Spansh.SpanshClient(
        new SignalThread.Elite.Spansh.SpanshClientOptions { SoftwareName = "EDNexus.Cli", SoftwareVersion = "dev" }, surveyHttp)),
    journalDirectory: dir);
// In memory only: the harness never writes the app's fleet file.
var fleet = new EDNexus.Core.Ship.FleetLoadoutCache(bus);

// --modes: a detector that follows the replay (journal timestamps are its clock) and logs each change.
var modesTimeline = new List<string>();
EDNexus.Core.Modes.ModeDetector? modes = null;
if (args.Contains("--modes"))
{
    modes = new EDNexus.Core.Modes.ModeDetector(bus, state,
        symbol => colonisation.Combined.Any(c => c.Remaining > 0 && c.Symbol == EDNexus.Core.Colonisation.CommodityName.Canonicalize(symbol)),
        followHistory: true);
    var lastModes = "";
    bus.SubscribeAny(e =>
    {
        var now = string.Join(", ", modes.ActiveModes);
        if (now == lastModes) return;
        lastModes = now;
        modesTimeline.Add($"  {e.Timestamp:yyyy-MM-dd HH:mm:ss}  {(now.Length == 0 ? "(none)" : now)}  ← {e.Event}");
    });
}

var liveCounts = new SortedDictionary<string, int>();
var voiceLog = new List<string>();
bus.SubscribeAny(e =>
{
    if (e.IsHistorical) return;
    liveCounts.TryGetValue(e.Event, out var c);
    liveCounts[e.Event] = c + 1;
});
voiceCallouts.CalloutRaised += callout => voiceLog.Add($"[{callout.Kind}] {callout.Text}");
bus.HandlerError += (e, ex) => Console.Error.WriteLine($"  [handler error on {e.Event}] {ex.Message}");

// --plugins: load plugins before the replay so their handlers see the historical events.
// A plugin that fails to load or throws is reported in the summary and never stops the run.
PluginHarness? plugins = null;
// Unloads plugins and removes the scratch copy on every exit path (return, exception, Ctrl+C below).
using var pluginsScope = new DisposeAction(() => plugins?.Dispose());
var liveMode = false;
Console.CancelKeyPress += (_, _) => { if (!liveMode) plugins?.Dispose(); };
if (pluginsRequested)
{
    try
    {
        plugins = new PluginHarness(bus, state, pluginsRoot: null, singlePluginFolder: pluginPath, options: new PluginHarnessOptions
        {
            // Read without side effects (no migration, no InstallId, no save): the harness never writes settings.json.
            AppSettings = trustPlugins ? null : new SettingsStore().Peek(),
            TrustAllDeclared = trustPlugins,
            UseRealPluginData = pluginsRealData,
        });
        plugins.Load();
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"  [plugins] could not start the plugin harness: {ex.Message}");
        return 2;
    }
    if (!plugins.HasPluginsFolder)
    {
        Console.Error.WriteLine($"  [plugins] no plugins folder could be determined (set {PluginPaths.OverrideEnvVar} to an absolute path); nothing was loaded.");
        if (pluginsStrict) return 2;
    }
}

var watcher = new JournalWatcher(dir, bus);
status.WriteLine("Replaying latest journal to warm up state...\n");
// Like the app: every journal on disk fills the fleet cache, then the latest is replayed as usual.
var fleetSweep = System.Diagnostics.Stopwatch.StartNew();
var fleetEvents = fleet.SweepHistory(dir);
fleetSweep.Stop();
powerplay.LoadCycleHistory(dir);   // earlier journals from this Powerplay cycle, as the app does
crime.LoadHistory(dir);            // bounties outlive a session: every journal on disk, as the app does
var ramTahEvents = ramTah.LoadHistory(dir);   // Ram Tah missions and Guardian sites: every journal on disk, as the app does
watcher.Replay();
plugins?.Drain(PluginHarness.ReplayDrainTimeout);
exploration.RequestLookup();
await exploration.WhenLookupSettledAsync();
lookahead.RequestLookups();
await lookahead.WhenSettledAsync();
factions.RequestLookup();
await factions.WhenLookupSettledAsync();

// Projects the app remembered for this commander: read-only here (the harness never writes), merged
// under whatever the replayed journal just showed, so a project not in the latest journal still lists.
if (state.Name is { Length: > 0 } cmdr)
{
    try
    {
        var projectStore = new ColonisationProjectStore(Path.GetDirectoryName(SettingsStore.DefaultPath())!);
        colonisation.Restore(projectStore.Load(cmdr));
    }
    catch (Exception ex) { Console.Error.WriteLine($"  [colonisation] could not read saved projects: {ex.Message}"); }
}

// The app's saved surveys, read-only, with this replay's progress applied on top.
try { surveys.Restore(new EDNexus.Core.Survey.RegionSurveyStore(Path.GetDirectoryName(SettingsStore.DefaultPath())!).Load()); }
catch (Exception ex) { Console.Error.WriteLine($"  [survey] could not read saved surveys: {ex.Message}"); }

// --twitch-card is a payload dump, not a state dump: print just the JSON the extension would
// receive, so it can be piped straight into a file or a POST body, then stop.
if (twitchCardOnly)
{
    var cardVisibility = args.Contains("--show-credits")
        ? StreamCardVisibility.Default with { Credits = true }
        : StreamCardVisibility.Default;
    var card = StreamCardMapper.Map(
        state, new StreamCardSources(ranks, exobio, mining, missions, ledger), cardVisibility);
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(
        card,
        new System.Text.Json.JsonSerializerOptions(StreamCardSnapshot.SerializerOptions) { WriteIndented = true }));
    return 0;
}

PrintState(state);
PrintShipExport(state, fleet, fleetEvents, fleetSweep.Elapsed);
PrintColonisation(colonisation, carrierCargo, state);
PrintShoppingList(colonisation, engineering, state);
PrintMarket(market, state);
PrintMaterials(state);
PrintExploration(exploration);
PrintLookahead(lookahead, lookaheadOnline);
PrintExplorationSession(explorationSession);
PrintExplorationProgress(explorationProgress);
PrintExobiology(exobio);
PrintEngineers(engineering);
PrintRanks(ranks);
PrintBounties(crime);
PrintRamTah(ramTah, state, ramTahEvents);
PrintStatistics(statistics);
PrintPowerplay(state, powerplay);
PrintFactions(factions, eliteBgsOnline);
PrintOverlay(state, exobio, colonisation, carrierCargo, ammo.Warning);
PrintCarrier();
PrintDiscordPresence(state);
PrintSession(ledger, state, exobio);
if (planId is not null) PrintEngineeringPlan(planId, planGrade, planRolls, state);
if (args.Contains("--services")) await PrintNearestServices(state);
if (modes is not null)
{
    Console.WriteLine();
    Console.WriteLine($"Activity modes over the replay ({modesTimeline.Count} changes):");
    foreach (var line in modesTimeline.TakeLast(60)) Console.WriteLine(line);
    if (modesTimeline.Count > 60) Console.WriteLine($"  … {modesTimeline.Count - 60} earlier changes not shown");
}
if (Array.IndexOf(args, "--trade-route") is var tr and >= 0) await PrintTradeRoute(state, args, tr);
if (Array.IndexOf(args, "--explore-route") is var er and >= 0) await PrintExplorationRoute(state, args, er);
if (Array.IndexOf(args, "--nearest-body") is var nb and >= 0) await PrintNearestBodies(state, args, nb);
await PrintSurveys(surveys, surveyRegion, args.Contains("--survey-scan"));
if (ravenProject is not null) await PrintRavenProject(ravenProject, colonisation, carrierCargo, state);

plugins?.PrintSummary(Console.Out);

if (args.Contains("--once"))
    return PluginExitCode();

liveMode = true;
Console.WriteLine("\nWatching live. Press Ctrl+C to stop.\n");
bus.SubscribeAny(e =>
{
    if (!e.IsHistorical) Console.WriteLine($"  {e.Timestamp.LocalDateTime:HH:mm:ss}  {e.Event}");
});

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, ev) => { ev.Cancel = true; cts.Cancel(); };
await watcher.RunAsync(cts.Token);

Console.WriteLine();
PrintState(state);
PrintColonisation(colonisation, carrierCargo, state);
PrintShoppingList(colonisation, engineering, state);
PrintMarket(market, state);
PrintMaterials(state);
PrintExploration(exploration);
PrintLookahead(lookahead, lookaheadOnline);
PrintExplorationSession(explorationSession);
PrintExplorationProgress(explorationProgress);
PrintExobiology(exobio);
PrintEngineers(engineering);
PrintRanks(ranks);
PrintBounties(crime);
PrintStatistics(statistics);
PrintPowerplay(state, powerplay);
PrintOverlay(state, exobio, colonisation, carrierCargo, ammo.Warning);
PrintCarrier();
PrintDiscordPresence(state);
PrintSession(ledger, state, exobio);
if (liveCounts.Count > 0)
{
    Console.WriteLine("\nLive events this session:");
    foreach (var kv in liveCounts.OrderByDescending(k => k.Value))
        Console.WriteLine($"  {kv.Value,4}  {kv.Key}");
}
if (voiceLog.Count > 0)
{
    Console.WriteLine("\nVoice callouts this session:");
    foreach (var line in voiceLog)
        Console.WriteLine($"  {line}");
}
if (plugins is not null)
{
    plugins.Drain(PluginHarness.LiveDrainTimeout);
    plugins.PrintSummary(Console.Out);
}
return PluginExitCode();

// Unloads plugins (so unload problems are known), then maps strict-mode problems to exit status 1.
int PluginExitCode()
{
    if (plugins is null) return 0;
    plugins.Unload();
    var problems = plugins.Problems;
    if (!pluginsStrict || problems.Count == 0) return 0;
    Console.Error.WriteLine($"  [plugins] strict: {problems.Count} problem(s):");
    foreach (var p in problems) Console.Error.WriteLine($"    - {p}");
    return 1;
}

static void PrintState(CommanderState s)
{
    string cr(long v) => v.ToString("N0") + " cr";
    Console.WriteLine("======== Commander ========");
    Console.WriteLine($"  CMDR      : {s.Name ?? "(unknown)"}");
    Console.WriteLine($"  Ship      : {s.Ship}{(s.ShipName is null ? "" : $" \"{s.ShipName}\"")}{(s.ShipIdent is null ? "" : $" [{s.ShipIdent}]")}");
    Console.WriteLine($"  Balance   : {cr(s.Balance)}");
    Console.WriteLine($"  System    : {s.StarSystem ?? "(unknown)"}");
    Console.WriteLine($"  Body      : {s.Body}");
    Console.WriteLine($"  Location  : {(s.Docked ? $"docked at {s.StationDisplayName}" : "in flight")}");
    if (s.Position is { } pos)
        Console.WriteLine($"  Surface   : {EDNexus.Core.Surface.SurfaceCoordinates.Format(pos.Latitude, pos.Longitude)}"
                          + (pos.Heading is double hd ? $", heading {hd:0}°" : "")
                          + (pos.Altitude is double alt ? $", alt {alt:N0} m" : "")
                          + (pos.PlanetRadius is double rad ? $", radius {rad / 1000:N0} km" : ", radius unknown")
                          + (pos.BodyName is null ? "" : $" on {pos.BodyName}"));
    Console.WriteLine($"  Fuel      : {s.FuelMain:0.0}{(s.FuelCapacity > 0 ? $" / {s.FuelCapacity:0.0}" : "")} t");
    if (s.Fsd is { BaseMass: > 0 } fsd)
        Console.WriteLine($"  Jump range: {fsd.JumpRangeWith(s.FuelMain, s.CargoTons):0.0} ly now"
                          + $" (journal best {fsd.MaxJumpRange:0.0}, mass {fsd.MassWith(s.FuelMain, s.CargoTons):0.0} t, {fsd.FullRangeJumps(s.FuelMain):0.#} full-range jumps)");
    if (s.Power is { } pw)
        Console.WriteLine($"  Power     : {pw.RetractedDraw:0.0} retracted / {pw.DeployedDraw:0.0} deployed of {pw.Capacity:0.0} MW"
                          + (pw.UnknownModules > 0 ? $"  ({pw.UnknownModules} unknown modules)" : "")
                          + (s.HardpointsDeployed ? "  [hardpoints out]" : ""));
    Console.WriteLine($"  Cargo     : {s.CargoTons:0} t ({s.Cargo.Count} commodities)");

    var m = s.Materials;
    Console.WriteLine($"  Materials : {m.TotalCount} total  (raw {m.Raw.Values.Sum()}, mfd {m.Manufactured.Values.Sum()}, enc {m.Encoded.Values.Sum()})");
    Console.WriteLine($"  Updated   : {s.LastUpdated.LocalDateTime:yyyy-MM-dd HH:mm:ss}");

    if (!s.Cargo.IsEmpty)
    {
        Console.WriteLine("  --- hold ---");
        foreach (var kv in s.Cargo.OrderByDescending(k => k.Value))
            Console.WriteLine($"      {kv.Value,4}  {kv.Key}");
    }
}

static void PrintShipExport(CommanderState s, EDNexus.Core.Ship.FleetLoadoutCache fleet, int sweptEvents, TimeSpan sweepTime)
{
    Console.WriteLine("\n======== Ship export ========");
    Console.WriteLine($"  Coriolis  : {EDNexus.Core.Ship.CoriolisShareLink.Build(s.LastLoadoutJson) ?? "(no loadout seen)"}");
    Console.WriteLine($"  EDSY      : {EDNexus.Core.Ship.EdsyShareLink.Build(s.LastLoadoutJson) ?? "(no loadout seen)"}");
    Console.WriteLine($"  JSON      : {(s.LastLoadoutJson is { } json ? $"{json.Length:N0} chars" : "(none)")}");

    var ships = fleet.Snapshot();
    Console.WriteLine($"  Fleet     : {ships.Count} ships, {ships.Count(x => x.HasLoadout)} cached loadouts"
                      + $"  (history sweep: {sweptEvents:N0} events in {sweepTime.TotalMilliseconds:N0} ms)");
    foreach (var ship in ships)
    {
        var where = ship.IsCurrent ? "current ship"
            : ship.InTransit ? "in transit"
            : ship.StationName is { } st ? $"{st}, {ship.StarSystem}"
            : ship.StarSystem ?? "location unknown";
        var seen = ship.LoadoutSeen is { } t ? $"loadout {t.LocalDateTime:yyyy-MM-dd HH:mm}" : "fly it once to export";
        Console.WriteLine($"    #{ship.ShipId,-4} {ship.ShipTypeName,-24} {Quote(ship.Name),-24} {ship.Ident ?? "",-7}  {where}  [{seen}]");
    }

    static string Quote(string? name) => name is null ? "" : $"\"{name}\"";
}

static void PrintShoppingList(ColonisationTracker colonisation, EngineeringTracker engineering, CommanderState s)
{
    // Side-effect-free read of the persisted settings; linked sources follow the card's toggles.
    var settings = new SettingsStore().Peek();

    var entries = new List<ShoppingEntry>(settings.Shopping.Manual);
    if (settings.Shopping.LinkColonisation)
        entries.AddRange(ShoppingListService.FromColonisationProjects(colonisation.FocusedSites));
    if (settings.Shopping.LinkEngineering)
        entries.AddRange(ShoppingListService.FromEngineering(settings.Engineering, engineering, s));
    var rows = ShoppingListService.Build(entries, s);

    Console.WriteLine("\n======== Shopping list ========");
    if (rows.Count == 0)
    {
        Console.WriteLine("  Nothing on the list (no manual lines, depot or pinned engineering goal).");
        return;
    }

    Console.WriteLine($"      {"held",7}  {"needed",7}  {"name",-34}  source");
    foreach (var r in rows)
        Console.WriteLine($"      {r.Held,7:N0}  {r.Needed,7:N0}  {r.Name,-34}  {string.Join(", ", r.Sources)}{(r.Satisfied ? "  ✓" : "")}");
}

static void PrintColonisation(ColonisationTracker tracker, CarrierCargoTracker carrierCargo, CommanderState s)
{
    var projects = tracker.Sites;
    var site = tracker.SelectedSite;
    if (site is null) return;

    Console.WriteLine("\n======== Colonisation ========");
    Console.WriteLine($"  Projects  : {projects.Count} known, {projects.Count(p => p.IsOpen)} open");
    foreach (var p in projects.OrderBy(p => !p.IsOpen).ThenByDescending(p => p.Updated))
    {
        var st = p.Complete ? "COMPLETE" : p.Failed ? "FAILED" : !p.IsOpen ? "supplied" : $"{p.Progress * 100:0.0}%";
        var mark = p.MarketId == site.MarketId ? "*" : " ";
        var sys = string.IsNullOrEmpty(p.StarSystem) || p.StarSystem == p.DisplayName ? "" : $"  ({p.StarSystem})";
        Console.WriteLine($"   {mark} {p.MarketId,-11} {st,9}  {p.TotalRemaining,8:N0} t left  {p.DisplayName}{sys}  [{p.Updated.LocalDateTime:yyyy-MM-dd HH:mm}]");
    }

    var combined = tracker.Combined;
    if (combined.Count > 0)
    {
        Console.WriteLine($"  --- all open projects combined ({combined.Sum(c => (long)c.Remaining):N0} t remaining) ---");
        Console.WriteLine($"      {"remaining",9}  commodity");
        foreach (var c in combined)
        {
            var split = c.Projects.Count > 1
                ? "  (" + string.Join(", ", c.Projects.Select(p => $"{p.ProjectName} {p.Remaining:N0}")) + ")" : "";
            Console.WriteLine($"      {c.Remaining,9:N0}  {c.Name}{split}");
        }
    }

    Console.WriteLine("  --- selected project ---");
    var where = site.StationName ?? site.StarSystem ?? $"market {site.MarketId}";
    var status = site.Complete ? "COMPLETE" : site.Failed ? "FAILED" : $"{site.Progress * 100:0.0}%";
    Console.WriteLine($"  Site      : {where}");
    Console.WriteLine($"  Progress  : {status}  ({site.CompletedCount}/{site.Resources.Count} commodities, {site.TotalRemaining:N0} t remaining)");

    var list = site.BuildShoppingList(s.Cargo, carrierCargo.Stock);
    if (list.Count == 0)
    {
        Console.WriteLine("  Nothing outstanding — depot fully supplied.");
        return;
    }

    Console.WriteLine("  --- shopping list (worst shortfall first) ---");
    Console.WriteLine($"      {"remaining",9}  {"in hold",8}  {"carrier",8}  {"to buy",8}  commodity");
    foreach (var item in list)
    {
        var hold = item.InHold > 0 ? item.Carrying.ToString("N0") : "-";
        var stored = item.OnCarrier > 0 ? item.OnCarrier.ToString("N0") : "-";
        var flag = item.CoveredByStock ? " ✓ enough on hand" : "";
        Console.WriteLine($"      {item.Remaining,9:N0}  {hold,8}  {stored,8}  {item.StillNeeded,8:N0}  {item.Name}{flag}");
    }
}

static void PrintMarket(MarketTracker tracker, CommanderState s)
{
    var snap = tracker.Current;
    if (snap is null) return;

    Console.WriteLine("\n======== Market ========");
    var where = snap.StationName ?? snap.StarSystem ?? $"market {snap.MarketId}";
    var system = snap.StarSystem is { Length: > 0 } sys && sys != snap.StationName ? $" ({sys})" : "";
    var sellable = snap.Commodities.Count(c => c.Sellable);
    Console.WriteLine($"  Station   : {where}{system}");
    Console.WriteLine($"  Board     : {snap.Commodities.Count} commodities · {sellable} the station buys");

    var valuation = snap.ValuateHold(s.Cargo);
    if (valuation.Count > 0)
    {
        Console.WriteLine($"  --- your hold, sold here ({snap.HoldValue(s.Cargo):N0} cr total) ---");
        Console.WriteLine($"      {"units",6}  {"unit cr",9}  {"total cr",12}  {"vs mean",8}  commodity");
        foreach (var i in valuation)
        {
            var vsMean = i.VsMean >= 0 ? $"+{i.VsMean:N0}" : i.VsMean.ToString("N0");
            Console.WriteLine($"      {i.Units,6:N0}  {i.UnitPrice,9:N0}  {i.Total,12:N0}  {vsMean,8}  {i.Name}");
        }
        return;
    }

    var topSells = snap.Sellable.Take(8).ToList();
    if (topSells.Count == 0) return;
    Console.WriteLine("  --- best sells here (station demand) ---");
    Console.WriteLine($"      {"sell cr",9}  {"vs mean",8}  {"demand",8}  commodity");
    foreach (var c in topSells)
    {
        var vsMean = c.SellVsMean >= 0 ? $"+{c.SellVsMean:N0}" : c.SellVsMean.ToString("N0");
        Console.WriteLine($"      {c.SellPrice,9:N0}  {vsMean,8}  {c.Demand,8:N0}  {c.Name}");
    }
}

static void PrintMaterials(CommanderState s)
{
    var views = MaterialInventory.All(s);
    if (views.All(v => v.TotalHeld == 0)) return;

    Console.WriteLine("\n======== Materials ========");
    foreach (var view in views)
        Console.WriteLine($"  {view.Category,-13}: {view.TotalHeld,6:N0} held across {view.Held.Count,3} materials"
                          + (view.FullCount > 0 ? $"  ({view.FullCount} at cap)" : ""));

    var capped = MaterialInventory.AtCap(s);
    if (capped.Count == 0) return;

    // At the cap the game bins further pickups, so this is the actionable list.
    Console.WriteLine("  --- at cap (trade these down) ---");
    Console.WriteLine($"      {"grade",5}  {"held",6}  material");
    foreach (var stock in capped)
        Console.WriteLine($"      {"G" + stock.Grade,5}  {stock.Held,6:N0}  {stock.Name}");
}

static void PrintExploration(SystemSurveyTracker tracker)
{
    if (tracker.Current is not { } survey) return;

    Console.WriteLine("\n======== Exploration ========");
    Console.WriteLine($"  System    : {survey.SystemName} — {survey.Found}{(survey.BodyCount is int n ? $"/{n}" : "")} bodies, Spansh: {survey.Lookup}");
    Console.WriteLine($"  To map    : {survey.UnclaimedMapValue:N0} cr");
    if (survey.Discovery != SystemDiscovery.NotChecked || survey.UnreportedBodies is not null)
        Console.WriteLine($"  Pre-scan  : {survey.Discovery}{(survey.UnreportedBodies is int u && u > 0 ? $", {u} bodies nobody has reported" : "")}");
    if (survey.BioValue.Max > 0)
        Console.WriteLine($"  Biology   : {survey.BioValue.Min:N0} – {survey.BioValue.Max:N0} cr");
    foreach (var b in survey.Bodies)
    {
        var tags = string.Join(" ", new[]
        {
            b.Terraformable ? "[TF]" : null,
            b.FirstDiscovery ? "[first discovery]" : null,
            b.FirstFootfall && b.BioSignals > 0 ? "[first footfall]" : null,
            b.FootfallUnknown ? "[footfall unknown]" : null,
            b.BioSignals > 0 ? $"[{b.BioSignals} bio{(b.GeneraFromApi ? ", Spansh genera" : "")}]" : null,
            b.MappedByMe ? "[mapped]" : null,
        }.Where(t => t is not null));
        var bio = b.BioRange is { } r ? $"  bio {r.Min:N0}–{r.Max:N0}" : "";
        Console.WriteLine($"    {b.Source,-7} {b.Name,-28} {b.Class,-28} {b.DistanceLs,8:N0} ls  map {b.MapValue,11:N0}{bio}  {tags}");
    }
}

static void PrintLookahead(RouteDiscoveryLookahead lookahead, bool online)
{
    var marks = lookahead.Current;
    Console.WriteLine("\n======== Route lookahead ========");
    if (!online)
    {
        Console.WriteLine("  Offline: pass --lookahead to look the next route systems up on Spansh.");
        if (marks.NavRoute.Count > 0) Console.WriteLine($"  Nav route : {marks.NavRoute.Count} upcoming system(s), not checked");
        return;
    }
    if (marks.NavRoute.Count == 0)
    {
        Console.WriteLine("  No in-game route plotted (NavRoute.json is empty or cleared).");
        return;
    }
    foreach (var m in marks.NavRoute)
    {
        var bodies = m.KnownBodies switch
        {
            null => "",
            0 => "no bodies reported",
            int known => $"{known}{(m.BodyCount is int n ? $"/{n}" : "/?")} bodies known",
        };
        Console.WriteLine($"    {m.Mark,-12} {m.Name,-34} {m.SystemAddress,16}  {bodies}");
    }
}

static void PrintExplorationSession(ExplorationSessionTally tally)
{
    var t = tally.Current;
    if (t.IsEmpty) return;
    Console.WriteLine("\n======== Exploration session ========");
    Console.WriteLine($"  Session        : {(t.StartedAt is { } at ? $"since {at.LocalDateTime:g}" : "start unknown")}{(t.Ended ? " (ended)" : "")}");
    Console.WriteLine($"  First discovery: {t.FirstDiscoveries,4}  +{t.FirstDiscoveryBonus:N0} cr");
    Console.WriteLine($"  First mapped   : {t.FirstMapped,4}  +{t.FirstMappedBonus:N0} cr");
    Console.WriteLine($"  First footfall : {t.FirstFootfalls,4}  +{t.FirstFootfallBonus:N0} cr (first-logged bio)");
    Console.WriteLine($"  Total bonus    : {t.TotalBonus:N0} cr");
}

/// <summary>
/// The Exploration Session card's figures: this session's estimated scan and mapping value, jumps,
/// distance and systems, the current system's share, and the focused body's facts.
/// </summary>
static void PrintExplorationProgress(ExplorationTracker tracker)
{
    var x = tracker.Snapshot;
    if (x.IsEmpty) return;
    var inv = System.Globalization.CultureInfo.InvariantCulture;
    Console.WriteLine("\n======== Exploration progress ========");
    Console.WriteLine($"  Session        : {(x.SessionStartedAt is { } at ? $"since {at.LocalDateTime:g}" : "start unknown")}");
    Console.WriteLine($"  Estimated value: {x.Session.Total:N0} cr (scans {x.Session.ScanValue:N0} + mapping {x.Session.MappingValue:N0})");
    Console.WriteLine($"  Bodies         : {x.Session.BodiesScanned} scanned, {x.Session.BodiesMapped} mapped ({x.Session.EfficientMaps} efficient), " +
                      $"{x.Session.FirstDiscoveries} first discoveries, {x.Session.FirstMapped} first mapped");
    Console.WriteLine($"  Travel         : {x.Travel.Jumps} jumps, {x.Travel.DistanceLy.ToString("N1", inv)} ly, {x.Travel.SystemsVisited} systems, " +
                      $"longest {x.Travel.LongestJumpLy.ToString("N2", inv)} ly; {x.SystemsFullyScanned} fully scanned");
    if (x.System is { } sys)
        Console.WriteLine($"  This system    : {sys.Cartography.BodiesScanned}{(sys.BodyCount is int n ? $"/{n}" : "")} scanned, " +
                          $"{sys.Cartography.BodiesMapped} mapped, {sys.Cartography.Total:N0} cr{(sys.AllBodiesFound ? " (all bodies found)" : "")}");
    if (x.FocusBody is { } b)
    {
        var facts = new List<string> { b.IsStar ? $"{b.Class}{b.StarSubclass} {b.Luminosity} star".Replace("  ", " ") : b.Class };
        if (b.Terraformable) facts.Add("terraformable");
        if (b.Mass is double m) facts.Add($"{m.ToString(m < 0.01 ? "0.####" : "N2", inv)} {(b.IsStar ? "M☉" : "M⊕")}");
        if (b.GravityG is double g) facts.Add($"{g.ToString("N2", inv)} g");
        if (b.TemperatureK is double k) facts.Add($"{k.ToString("N0", inv)} K");
        if (b.Atmosphere is { } atmo) facts.Add(atmo.Length > 0 ? atmo : "no atmosphere");
        if (b.Volcanism is { } volc) facts.Add(volc.Length > 0 ? volc : "no volcanism");
        if (b.Landable == true) facts.Add("landable");
        if (b.Signals.Count > 0) facts.Add("signals: " + string.Join(", ", b.Signals.Select(s => $"{s.Type} x{s.Count}")));
        Console.WriteLine($"  Focus body     : {string.Join(" | ", facts)}");
        Console.WriteLine($"                   scan {b.ScanValue:N0} cr{(b.IsStar ? "" : $", mapped {b.MappedValue:N0} cr")}" +
                          $"{(b.WasDiscovered == false ? ", first discovery" : "")}{(b.MappedByMe ? ", mapped by you" : "")}");
    }
}

static void PrintExobiology(ExobiologyTracker tracker)
{
    var session = tracker.Session;
    var bodies = tracker.Bodies;
    if (bodies.Count == 0 && session.Pending.Count == 0 && session.SoldValue == 0) return;

    Console.WriteLine("\n======== Exobiology ========");

    if (tracker.CurrentBody is { } here)
    {
        var genera = here.Genera.Count > 0
            ? string.Join(", ", here.Genera.Select(g => $"{g.Name} ({g.SampleDistanceMeters} m)"))
            : "(not mapped)";
        Console.WriteLine($"  Here      : {here.BodyName} — {here.SignalCount} bio signal(s): {genera}"
                          + (here.IsUndiscovered ? "  [first footfall likely — 5× first-logged]" : ""));
        if (here.ValueRange is { } r)
            Console.WriteLine($"  Estimate  : {r.Min:N0} – {r.Max:N0} cr");
        if (here.Environment is { } env)
            Console.WriteLine($"  Physics   : {env.PlanetClass}, {(env.Atmosphere.Length > 0 ? env.Atmosphere : "no atmosphere")}, "
                              + $"{env.SurfaceTemperatureK:0} K, {env.SurfaceGravityG:0.00} g");
        // A mapped body's list is already narrow; an unmapped one can run long.
        foreach (var p in here.Predictions.Take(here.Genera.Count > 0 ? int.MaxValue : 8))
            Console.WriteLine($"    candidate {p.EstimatedValue,12:N0} cr  {p.SampleDistanceMeters,4} m  {p.Species.Name}"
                              + (here.Identified.Any(s => s.Symbol == p.Species.Symbol) ? "  (sampled)" : ""));
    }

    if (tracker.ActiveScan is { } scan)
        Console.WriteLine($"  Sampling  : {scan.SpeciesName} {scan.Progress} on {scan.BodyName}, {scan.Value:N0} cr when complete"
                          + (scan.SampleDistanceMeters > 0 ? $" — {scan.SampleDistanceMeters} m between samples" : ""));

    Console.WriteLine($"  Pending   : {session.PendingValue:N0} cr across {session.Pending.Count} sample(s)");
    Console.WriteLine($"  Sold      : {session.SoldValue:N0} cr from {session.SoldCount} sample(s)"
                      + (session.SoldBonus > 0 ? $"  (incl. {session.SoldBonus:N0} cr first-logged bonus)" : ""));
    if (tracker.NewDiscoveries > 0)
        Console.WriteLine($"  New codex : {tracker.NewDiscoveries} first "
                          + (tracker.NewDiscoveries == 1 ? "discovery" : "discoveries") + " this session");

    if (session.Pending.Count > 0)
    {
        Console.WriteLine("  --- analysed, waiting on Vista Genomics ---");
        Console.WriteLine($"      {"expected cr",12}  {"base cr",12}  species");
        foreach (var p in session.Pending)
            Console.WriteLine($"      {p.Value,12:N0}  {p.BaseValue,12:N0}  {p.SpeciesName} ({p.BodyName})"
                              + (p.FirstFootfall ? "  [first footfall]" : ""));
    }

    if (bodies.Count > 0)
    {
        Console.WriteLine("  --- bodies with bio signals ---");
        foreach (var b in bodies.Take(10))
        {
            var range = b.ValueRange is { } r2 ? $"{r2.Min,12:N0} – {r2.Max,12:N0} cr" : "  (FSS only — map it)";
            Console.WriteLine($"      {b.SignalCount,2}  {range}  {b.BodyName}");
        }
    }
}

/// <summary>
/// Cost an engineering roll against the live inventory — the shopping-list answer to
/// "what do I still need for G5 Dirty Drives?". With no blueprint id, lists what can be planned.
/// </summary>
static void PrintEngineeringPlan(string blueprintId, int grade, int rolls, CommanderState s)
{
    var catalog = EngineeringCatalog.Default;

    if (blueprintId.Length == 0 || catalog.Blueprint(blueprintId) is null)
    {
        if (blueprintId.Length > 0)
            Console.WriteLine($"\nUnknown blueprint '{blueprintId}'.");
        Console.WriteLine("\n======== Blueprints ========");
        foreach (var b in catalog.Blueprints.OrderBy(b => b.Module).ThenBy(b => b.Name))
            Console.WriteLine($"  {b.Id,-40}  {b.Module} — {b.Name} (to G{b.MaxGrade})");
        return;
    }

    var blueprint = catalog.Blueprint(blueprintId)!;
    var plan = EngineeringPlanner.Plan(blueprintId, grade, s, rolls);

    Console.WriteLine($"\n======== Engineering plan ========");
    Console.WriteLine($"  {blueprint.Module} — {blueprint.Name}  G{grade} x{rolls}");

    if (plan.Materials.Count == 0)
    {
        Console.WriteLine($"  Grade {grade} is not defined for this blueprint (max G{blueprint.MaxGrade}).");
        return;
    }

    Console.WriteLine($"  {(plan.Ready ? "Ready to roll — everything aboard." : $"{plan.Shopping.Count} material(s) short, {plan.TotalShortfall:N0} unit(s) to find.")}");
    Console.WriteLine($"      {"held",6} {"need",6} {"short",6}  material");
    foreach (var m in plan.Materials)
    {
        var mark = m.Satisfied ? "  " : "! ";
        Console.WriteLine($"    {mark}{m.Held,6:N0} {m.Needed,6:N0} {m.Shortfall,6:N0}  {m.Name} (G{m.Grade} {m.Category.ToLowerInvariant()})");
        foreach (var t in EngineeringPlanner.TradeOptions(m, s, limit: 2))
            Console.WriteLine($"            → trade {t.Cost:N0} x {t.Source.Name} (G{t.Source.Grade})");
    }
}

/// <summary>
/// The engineer unlock path: where the commander stands with each, and the one thing to do next.
/// Silent when the journal has never mentioned an engineer, since then there is nothing to report.
/// </summary>
static void PrintEngineers(EngineeringTracker tracker)
{
    var standings = tracker.Standings();
    if (standings.All(x => x.Status == EngineerStatus.Unknown)) return;

    var unlocked = standings.Count(x => x.IsUnlocked);
    var maxed = standings.Count(x => x.IsMaxed);

    Console.WriteLine("\n======== Engineers ========");
    Console.WriteLine($"  Unlocked  : {unlocked} of {standings.Count}  ({maxed} at grade 5)");

    var todo = standings.Where(x => !x.IsMaxed).ToList();
    if (todo.Count == 0)
    {
        Console.WriteLine("  Every engineer is at grade 5 — nothing left to unlock.");
        return;
    }

    Console.WriteLine("  --- next step, most actionable first ---");
    foreach (var s in todo.Take(12))
    {
        Console.WriteLine($"    {s.StatusLabel,-8} {s.Engineer.Name}  ({s.Engineer.Location})");
        Console.WriteLine($"             {s.NextStep}");
    }
    if (todo.Count > 12) Console.WriteLine($"    … and {todo.Count - 12} more.");
}

/// <summary>
/// A preview of exactly what the in-game overlay would show right now, computed the same way the
/// app does (<see cref="OverlayContentBuilder"/>) — the fastest way to check the overlay's content
/// against real journal data without launching the desktop app.
/// </summary>
static void PrintOverlay(CommanderState s, ExobiologyTracker exobio, ColonisationTracker colonisation, CarrierCargoTracker carrierCargo, EDNexus.Core.Ship.AmmoWarning? ammo)
{
    var content = OverlayContentBuilder.Build(s, exobio.CurrentBody, colonisation.ActiveSite, route: null, exobio.ActiveScan, carrierCargo.Stock, ammo: ammo);

    Console.WriteLine("\n======== Overlay preview ========");
    Console.WriteLine($"  System    : {content.StarSystem ?? "(unknown)"}");
    Console.WriteLine($"  Next jump : {content.NextJumpSystem ?? "(no route plotted)"}");
    Console.WriteLine($"  Fuel      : {content.FuelMain?.ToString("0.0") ?? "-"}{(content.FuelCapacity > 0 ? $" / {content.FuelCapacity:0.0}" : "")} t"
                      + (content.FuelLow ? "  ⚠ LOW" : ""));
    if (content.Ammo is { } a)
        Console.WriteLine($"  Ammo      : ⚠ {(a.IsLow ? a.Detail : "check it: weapons used since the last restock")}{(a.CanRestock ? "" : " (no restock here)")}");
    if (content.HasBioSignals)
        Console.WriteLine($"  Bio       : {content.BioSignalCount} signal(s) on {content.BioSignalBody}");
    if (content.BioSignalDetail is { } bioDetail)
        Console.WriteLine($"  Bio hint  : {bioDetail}");
    switch (content.Carrier)
    {
        case { Phase: OverlayCarrierPhase.JumpScheduled } c:
            Console.WriteLine($"  Carrier   : → {c.Destination}, jumps in {(c.Remaining is { } r ? r.ToString(@"h\:mm\:ss") : "(unknown)")}");
            break;
        case { Phase: OverlayCarrierPhase.Cooldown } c:
            Console.WriteLine($"  Carrier   : cooldown {c.Remaining:m\\:ss}");
            break;
        default:
            Console.WriteLine($"  Carrier   : (no jump or cooldown running; last jump {s.CarrierLastJumpTime?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "not seen"})");
            break;
    }
    if (content.HasColonisationShortfall)
    {
        Console.WriteLine("  Shortfall :");
        foreach (var line in content.ColonisationShortfalls)
            Console.WriteLine($"      {line.Remaining,6:N0}  {line.Name}");
    }
}

/// <summary>
/// What Discord Rich Presence would show for the replayed state under each privacy combination
/// (issue #50; hiding the system also drops the Inara link, since Inara shows location), mapped through the same pure <see cref="DiscordPresenceMapper"/> the app uses. The CLI
/// never connects to Discord; this is a preview only.
/// </summary>
static void PrintDiscordPresence(CommanderState s)
{
    var now = DateTimeOffset.UtcNow;
    Console.WriteLine("\n======== Discord presence preview ========");
    foreach (var (label, privacy) in new[]
    {
        ("all shown", DiscordPrivacyOptions.Default),
        ("hide system", new DiscordPrivacyOptions(ShowSystem: false, ShowCommander: true)),
        ("hide cmdr", new DiscordPrivacyOptions(ShowSystem: true, ShowCommander: false)),
        ("hide both", new DiscordPrivacyOptions(ShowSystem: false, ShowCommander: false)),
    })
    {
        var p = DiscordPresenceMapper.Map(s, now, now, privacy);
        var buttons = string.Join(", ", p.Buttons.Select(b => b.Label));
        Console.WriteLine($"  {label,-11} : {p.Details ?? "(no details)"} | {p.State} | buttons: {buttons}");
    }
}

/// <summary>
/// Nearest stations offering each catalogued service, measured from the commander's current system.
/// Network-backed and uncached, so it only runs behind --services rather than on every replay.
/// </summary>
// What adopting a Raven Colonial project in the Colonisation card would show: one read-only GET, uncached.
static async Task PrintRavenProject(string input, ColonisationTracker tracker, CarrierCargoTracker carrierCargo, CommanderState s)
{
    Console.WriteLine();
    Console.WriteLine("======== Raven Colonial project ========");
    if (!SignalThread.Elite.RavenColonial.RavenBuildId.TryParse(input, out var buildId))
    {
        Console.WriteLine("  Not a Raven Colonial project link or build id.");
        return;
    }

    Console.WriteLine($"  Build id  : {buildId}");
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    var lookup = new RavenColonialProjectLookup(new SignalThread.Elite.RavenColonial.RavenColonialClient(
        new SignalThread.Elite.RavenColonial.RavenColonialClientOptions { SoftwareName = "EDNexus.Cli", SoftwareVersion = "dev" }, http));
    var result = await lookup.GetByIdAsync(buildId);
    if (result.Error is { } error) { Console.WriteLine($"  Lookup failed: {error}"); return; }
    if (result.Project is not { } project) { Console.WriteLine("  Raven Colonial has no project with that id."); return; }

    var delivered = Math.Max(0, project.MaxNeed - project.SumRemaining);
    var local = project.MarketId is long m ? tracker.Sites.FirstOrDefault(p => p.MarketId == m) : null;
    Console.WriteLine($"  Project   : {project.BuildName}  ({project.SystemName})");
    Console.WriteLine($"  Depot     : {(project.MarketId is long id ? $"market {id}" : "not linked")}{(local is null ? "" : "  - tracked locally as " + local.DisplayName)}");
    Console.WriteLine($"  Shared    : {(project.Complete ? "COMPLETE" : $"{project.SumRemaining:N0} t still needed, {delivered:N0} of {project.MaxNeed:N0} t delivered")}");
    Console.WriteLine($"  Commanders: {(project.Contributors.Count == 0 ? "-" : string.Join(", ", project.Contributors))}");

    var list = project.ToOwedSite(tracker.Sites).BuildShoppingList(s.Cargo, carrierCargo.Stock);
    if (list.Count == 0) return;
    Console.WriteLine($"      {"remaining",9}  {"to buy",7}  commodity");
    foreach (var i in list)
        Console.WriteLine($"      {i.Remaining,9:N0}  {i.StillNeeded,7:N0}  {i.Name}");
}

static async Task PrintNearestServices(CommanderState s)
{
    Console.WriteLine();
    Console.WriteLine("======== Nearest services ========");
    if (s.StarSystem is not { Length: > 0 } system)
    {
        Console.WriteLine("  No current system in this journal - nothing to measure from.");
        return;
    }

    Console.WriteLine($"  Measured from {system} via Spansh.");
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    var finder = new SpanshStationServiceFinder(new SignalThread.Elite.Spansh.SpanshClient(
        new SignalThread.Elite.Spansh.SpanshClientOptions { SoftwareName = "EDNexus.Cli", SoftwareVersion = "dev" }, http));

    foreach (var service in StationServices.All)
    {
        // Services with flavours are asked per flavour: "nearest material trader" is the wrong
        // question when a trader only deals in one of Raw/Manufactured/Encoded.
        IReadOnlyList<string?> flavours = service.HasFlavours ? service.Flavours.Select(f => (string?)f).ToList() : new string?[] { null };
        foreach (var flavour in flavours)
        {
            var label = flavour is null ? service.Label : $"{service.Label} ({flavour})";
            var found = await finder.FindAsync(new StationServiceQuery(service, system, flavour, MaxResults: 1));
            if (!found.IsOk)
            {
                Console.WriteLine($"  {label,-34}: lookup failed ({found.Error})");
                continue;
            }
            if (found.Stations.Count == 0)
            {
                Console.WriteLine($"  {label,-34}: none found");
                continue;
            }

            var top = found.Stations[0];
            Console.WriteLine(
                $"  {label,-34}: {top.Station} [{top.System}]  {top.DistanceLy:0.0} ly  " +
                $"{top.DistanceToArrivalLs:N0} Ls  pad {(top.HasLargePad ? "L" : "-")}" +
                (top.Flavour is { Length: > 0 } f ? $"  ({f})" : ""));
        }
    }
}

/// <summary>
/// Region surveys: the app's saved ones (read-only), and, with --survey / --survey-boxel, a new one listed
/// on Spansh and filled from every journal on disk. Never written anywhere.
/// </summary>
static async Task PrintSurveys(EDNexus.Core.Survey.RegionSurveyService surveys, EDNexus.Core.Survey.SurveyRegion? region, bool scanGoal)
{
    Console.WriteLine();
    Console.WriteLine("======== Region surveys ========");
    var pos = surveys.Position;
    Console.WriteLine(pos is null
        ? "  Position: unknown (no StarPos in this journal)"
        : $"  Position: {surveys.CurrentSystem} ({pos.X:0.##}, {pos.Y:0.##}, {pos.Z:0.##})");
    if (region is not null)
    {
        var goal = scanGoal ? EDNexus.Core.Survey.SurveyGoal.Scan : EDNexus.Core.Survey.SurveyGoal.Visit;
        Console.WriteLine($"  Creating {region.Kind} survey of {region.Centre}{(region.Kind == EDNexus.Core.Survey.SurveyRegionKind.Sphere ? $" r={region.RadiusLy:0.#} ly" : "")}, goal {goal} ...");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var created = await surveys.CreateAsync(region, goal, "CLI");
        if (!created.IsOk)
        {
            Console.WriteLine($"  Could not create it: {created.Error}{(created.Detail is { } d ? $" ({d})" : "")}");
        }
        else
        {
            Console.WriteLine($"  Listed {created.Survey!.Total} systems in {watch.Elapsed.TotalSeconds:0.0}s; sweeping journal history ...");
            watch.Restart();
            await surveys.WhenHistorySweptAsync();
            Console.WriteLine($"  History swept in {watch.Elapsed.TotalSeconds:0.0}s.");
        }
    }

    var all = surveys.Surveys;
    if (all.Count == 0)
    {
        Console.WriteLine("  No surveys (create one in the app's Region Survey card, or pass --survey <centre> <radius>).");
        return;
    }
    foreach (var s in all)
    {
        var shape = s.Region.Kind == EDNexus.Core.Survey.SurveyRegionKind.Sphere
            ? $"sphere {s.Region.RadiusLy:0.#} ly around {s.Region.Centre}"
            : $"boxel {s.Region.Centre}{(s.Region.Boxel is { } b ? $" ({b.EdgeLy} ly cube)" : "")}";
        Console.WriteLine($"  [{s.Id[..8]}] {(s.Label.Length > 0 ? s.Label + ": " : "")}{shape}, via {s.Source}{(s.Truncated ? " (truncated)" : "")}");
        Console.WriteLine($"    {s.Total} systems, {s.Visited} visited, {s.Scanned} scanned, {s.Remaining} remaining (goal {s.Goal}){(s.IsComplete ? " - complete" : "")}");
        if (s.Next is { } next)
            Console.WriteLine($"    Next: {next.Name}  {next.DistanceLy:0.0} ly{(s.DistancesFromCentre ? " from the centre" : "")}{(next.BodyCount is { } bc ? $", {bc} bodies" : "")}");
        var tour = surveys.Tour(s.Id, 8);
        if (tour.Count > 0)
            Console.WriteLine("    Order: " + string.Join(" -> ", tour.Select(t => $"{t.Name} ({t.DistanceLy:0.0})")));
        var done = surveys.Remaining(s.Id, int.MaxValue).Count;
        if (done != s.Remaining) Console.WriteLine($"    !! remaining list ({done}) disagrees with the count ({s.Remaining})");
    }
}

/// <summary>
/// The most profitable trade route from the docked station, via Spansh's trade router. The optional two
/// arguments after --trade-route are the hop count and the longest hop in ly. Network-backed and uncached,
/// so it only runs when asked.
/// </summary>
static async Task PrintTradeRoute(CommanderState s, string[] args, int at)
{
    Console.WriteLine();
    Console.WriteLine("======== Trade route ========");
    var hops = at + 1 < args.Length && int.TryParse(args[at + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) && h > 0 ? h : 4;
    var hopLy = at + 2 < args.Length && double.TryParse(args[at + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0 ? d : 30;

    var start = TradeRouteStart.FromState(s);
    if (start.Station is null || start.System is null)
    {
        Console.WriteLine("  Not docked at the end of this journal - a trade route starts at a station.");
        return;
    }
    if (start.CargoCapacity <= 0)
    {
        Console.WriteLine("  No cargo rack in the last Loadout (or no Loadout seen) - nothing to haul with.");
        return;
    }
    if (start.Capital <= 0)
    {
        Console.WriteLine("  No credit balance seen - nothing to buy the first load with.");
        return;
    }

    var request = new TradeRouteRequest(start.System, start.Station, start.MarketId, start.CargoCapacity, start.Capital, hops, hopLy)
    {
        RequiresLargePad = start.NeedsLargePad ?? false,
    };
    Console.WriteLine($"  From {start.Station} [{start.System}]{(start.MarketId is { } m ? $" (market {m})" : "")}");
    Console.WriteLine($"  {start.CargoCapacity} t cargo, {start.Capital:N0} cr, {hops} hops of <= {hopLy:0.#} ly, large pad {(request.RequiresLargePad ? "required" : "not required")}");

    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    var router = new SpanshTradeRouter(new SignalThread.Elite.Spansh.SpanshClient(
        new SignalThread.Elite.Spansh.SpanshClientOptions { SoftwareName = "EDNexus.Cli", SoftwareVersion = "dev" }, http));
    var result = await router.PlotAsync(request);
    if (!result.IsOk)
    {
        Console.WriteLine($"  Plot failed: {result.Error}");
        return;
    }
    if (result.Plan!.Legs.Count == 0)
    {
        Console.WriteLine("  No profitable route found with these limits.");
        return;
    }

    var now = DateTimeOffset.UtcNow;
    for (var i = 0; i < result.Plan.Legs.Count; i++)
    {
        var leg = result.Plan.Legs[i];
        var age = leg.To.Age(now) is { } a ? $", prices {a.TotalHours:0}h old" : "";
        Console.WriteLine($"  {i + 1}. {leg.From.Station} [{leg.From.System}] -> {leg.To.Station} [{leg.To.System}]  {leg.DistanceLy:0.0} ly, {leg.To.DistanceToArrivalLs:N0} Ls{age}");
        foreach (var c in leg.Cargo)
            Console.WriteLine($"       {c.Tons,4} t {c.Commodity,-28} buy {c.BuyPrice,7:N0}  sell {c.SellPrice,7:N0}  +{c.ProfitPerTon:N0}/t = {c.Profit:N0} cr");
        Console.WriteLine($"       leg profit {leg.Profit:N0} cr, running {leg.CumulativeProfit:N0} cr");
    }
    Console.WriteLine($"  Total: {result.Plan.TotalProfit:N0} cr over {result.Plan.TotalDistanceLy:0.0} ly via {router.SourceName}.");
}

/// <summary>
/// A Road to Riches or exobiology route from the current system at the ship's laden range, via Spansh. The
/// arguments after --explore-route are the router (riches|exobio), the radius in ly and the minimum body value.
/// Network-backed and uncached, so it only runs when asked; a failure prints Spansh's reason.
/// </summary>
static async Task PrintExplorationRoute(CommanderState s, string[] args, int at)
{
    Console.WriteLine();
    Console.WriteLine("======== Exploration route ========");
    var which = at + 1 < args.Length && !args[at + 1].StartsWith("--") ? args[at + 1].ToLowerInvariant() : "riches";
    var mode = which switch
    {
        "riches" or "rtr" => RouteMode.RoadToRiches,
        "exobio" or "exobiology" => RouteMode.Exobiology,
        _ => (RouteMode?)null,
    };
    if (mode is null)
    {
        Console.WriteLine($"  Unknown router '{which}' - use riches or exobio.");
        return;
    }
    var radius = at + 2 < args.Length && int.TryParse(args[at + 2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) && r > 0 ? r : 25;
    var minValue = at + 3 < args.Length && int.TryParse(args[at + 3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : 100_000;

    if (s.StarSystem is not { Length: > 0 } system)
    {
        Console.WriteLine("  No current system in this journal - nothing to plot from.");
        return;
    }
    var range = s.Fsd?.PlanningRange(s.CargoTons) ?? 0;
    if (range <= 0)
    {
        Console.WriteLine("  No FSD in the last Loadout (or no Loadout seen) - no jump range to plot with.");
        return;
    }

    Console.WriteLine($"  {mode} from {system} at {range:0.0} ly ({s.CargoTons:0} t cargo), radius {radius} ly, min value {minValue:N0} cr");
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    var plotter = new SpanshRoutePlotter(new SignalThread.Elite.Spansh.SpanshClient(
        new SignalThread.Elite.Spansh.SpanshClientOptions { SoftwareName = "EDNexus.Cli", SoftwareVersion = "dev" }, http));
    var outcome = await plotter.PlotDetailedAsync(new RoutePlotRequest(system, "", range, Mode: mode.Value)
    {
        Survey = new SurveyRouteOptions(RadiusLy: radius, MinValue: minValue),
    });
    if (outcome.Plan is not { } plan)
    {
        Console.WriteLine($"  Plot failed: {outcome.Error}");
        return;
    }

    for (var i = 0; i < plan.Hops.Count; i++)
    {
        var hop = plan.Hops[i];
        Console.WriteLine($"  {i,2}. {hop.System}  {hop.Jumps} jumps, {hop.DistanceJumpedLy:0.0} ly, {hop.DistanceRemainingLy:0.0} ly left");
        foreach (var b in hop.Bodies ?? Array.Empty<RouteBody>())
        {
            Console.WriteLine($"        {b.Name,-34} {b.SubType,-26} {b.DistanceToArrivalLs,9:N0} Ls  {b.ValueFor(plan.Mode),13:N0} cr{(b.IsTerraformable ? "  terraformable" : "")}");
            foreach (var l in b.Landmarks ?? Array.Empty<RouteLandmark>())
                Console.WriteLine($"          {l.Count}x {(l.Subtype.Length > 0 ? l.Subtype : l.Type)}  {l.Value:N0} cr");
        }
    }
    Console.WriteLine($"  Total: {plan.WaypointCount} systems, {plan.BodyCount()} bodies, {plan.TotalBodyValue():N0} cr, {plan.TotalJumps} jumps via {plotter.SourceName}.");
}

/// <summary>The nearest bodies of one type to the current system, via Spansh's body search. Network-backed and uncached.</summary>
static async Task PrintNearestBodies(CommanderState s, string[] args, int at)
{
    Console.WriteLine();
    Console.WriteLine("======== Nearest bodies ========");
    var which = at + 1 < args.Length && !args[at + 1].StartsWith("--") ? args[at + 1].ToLowerInvariant() : "earthlike";
    BodySearchKind? kind = which switch
    {
        "earthlike" or "elw" => BodySearchKind.EarthLike,
        "water" or "ww" => BodySearchKind.WaterWorld,
        "ammonia" or "aw" => BodySearchKind.Ammonia,
        "hmc" => BodySearchKind.HighMetalContent,
        _ => null,
    };
    if (kind is null)
    {
        Console.WriteLine($"  Unknown body type '{which}' - use earthlike, water, ammonia or hmc.");
        return;
    }
    if (s.StarSystem is not { Length: > 0 } system)
    {
        Console.WriteLine("  No current system in this journal - nothing to measure from.");
        return;
    }

    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    var finder = new SpanshBodyFinder(new SignalThread.Elite.Spansh.SpanshClient(
        new SignalThread.Elite.Spansh.SpanshClientOptions { SoftwareName = "EDNexus.Cli", SoftwareVersion = "dev" }, http));
    var result = await finder.FindAsync(new BodySearchRequest(system, kind.Value));
    Console.WriteLine($"  {SpanshBodyFinder.SubTypeFor(kind.Value)} nearest {system} via {finder.SourceName}:");
    if (!result.IsOk)
    {
        Console.WriteLine($"  Lookup failed: {result.Error}");
        return;
    }
    if (result.Hits!.Count == 0) Console.WriteLine("  None found.");
    foreach (var h in result.Hits)
        Console.WriteLine($"  {h.Name,-38} [{h.System}]  {h.DistanceLy,7:0.0} ly  {h.DistanceToArrivalLs,9:N0} Ls{(h.IsLandable ? "  landable" : "")}");
}

/// <summary>
/// Pilot rank standing across the five tracked ladders. Elite ranks are flagged with a star; a rank
/// at the top of its ladder shows "max" rather than a meaningless percentage.
/// </summary>
static void PrintRanks(RankTracker tracker)
{
    Console.WriteLine();
    Console.WriteLine("======== Ranks ========");
    if (!tracker.HasData)
    {
        Console.WriteLine("  No Rank/Progress events in this journal.");
        return;
    }

    foreach (var rank in tracker.All)
    {
        var progress = rank.IsMaxed ? "max" : $"{rank.Percent,3}%";
        Console.WriteLine($"  {rank.Label,-13}: {rank.Name,-18} {progress}{(rank.IsElite ? "  *" : "")}");
    }
}

/// <summary>
/// Lifetime statistics from the latest Statistics snapshot (written at login): wealth, time played,
/// earnings per activity, and the headline exploration/trade figures the Stats card shows.
/// </summary>
static void PrintStatistics(EDNexus.Core.Statistics.StatisticsTracker tracker)
{
    Console.WriteLine();
    Console.WriteLine("======== Statistics ========");
    if (tracker.Latest is not { } s)
    {
        Console.WriteLine("  No Statistics event in this journal.");
        return;
    }

    Console.WriteLine($"  Snapshot     : {s.Timestamp.LocalDateTime:g}");
    if (s.Bank?.CurrentWealth is { } wealth) Console.WriteLine($"  Total wealth : {wealth:N0} cr");
    if (s.Exploration?.TimePlayed is { } played) Console.WriteLine($"  Time played  : {Math.Floor(played.TotalHours):N0} h");
    if (s.Bank?.OwnedShipCount is { } ships) Console.WriteLine($"  Ships owned  : {ships:N0}");
    Console.WriteLine("  Earnings by activity:");
    foreach (var e in s.Earnings)
        Console.WriteLine($"    {e.Activity,-16} {e.Credits,18:N0} cr");
    if (s.Exploration is { } x)
        Console.WriteLine($"  Exploration  : {x.SystemsVisited:N0} systems, {x.TotalHyperspaceJumps:N0} jumps, {x.TotalHyperspaceDistance:N0} ly");
    if (s.Combat is { } c)
        Console.WriteLine($"  Combat       : {c.BountiesClaimed:N0} bounties, {c.CombatBonds:N0} bonds");
    if (s.Trading is { } t)
        Console.WriteLine($"  Trade        : {t.MarketsTradedWith:N0} markets, best trade {t.HighestSingleTransaction:N0} cr");
}

/// <summary>
/// Bounties and fines on the commander from every journal on disk: totals, this session's live
/// crimes (none in a replay) and the five factions holding the most, as the Bounties card shows them.
/// </summary>
static void PrintBounties(CrimeTracker tracker)
{
    Console.WriteLine();
    Console.WriteLine("======== Bounties ========");
    // Printed even with a clean record: a bounty picked up and paid off this session still shows here.
    Console.WriteLine($"  Session   : {tracker.SessionCrimes:N0} crimes, {tracker.SessionBounty:N0} cr bounty, {tracker.SessionFines:N0} cr fines");
    var all = tracker.Jurisdictions;
    if (all.Count == 0)
    {
        Console.WriteLine("  No bounties or fines on record.");
        return;
    }

    Console.WriteLine($"  Bounty    : {tracker.TotalBounty:N0} cr");
    Console.WriteLine($"  Fines     : {tracker.TotalFines:N0} cr");
    Console.WriteLine($"  Factions  : {all.Count}");
    foreach (var j in tracker.Top(5))
    {
        var unconfirmed = j.HasUnconfirmed ? $"  ({j.UnconfirmedBounty + j.UnconfirmedFine:N0} cr unconfirmed)" : "";
        Console.WriteLine($"    {j.Faction,-36} bounty {j.Bounty,12:N0}  fines {j.Fine,9:N0}  crimes {j.Crimes,3}{unconfirmed}");
    }
    if (all.Count > 5) Console.WriteLine($"    +{all.Count - 5} more");
}

static void PrintRamTah(EDNexus.Core.RamTah.RamTahTracker tracker, CommanderState s, int historyEvents)
{
    var snap = tracker.Snapshot(s);
    Console.WriteLine();
    Console.WriteLine("======== Ram Tah ========");
    Console.WriteLine($"  History   : {historyEvents:N0} candidate events swept from every journal on disk");
    if (snap.Active.Count == 0 && snap.Ended.Count == 0)
        Console.WriteLine("  No Ram Tah missions seen.");
    foreach (var m in snap.Active.Concat(snap.Ended))
    {
        var needs = m.Requirements.Count == 0 ? "requirements not reported"
            : string.Join(", ", m.Requirements.Select(r => $"{r.Required}x {r.DisplayName}"));
        Console.WriteLine($"    [{m.Status,-9}] {m.Title}  ({needs})");
    }
    foreach (var n in snap.Needs)
        Console.WriteLine($"    need {n.DisplayName,-32} held {n.Held,5} / {n.Required,-5} missing {n.Missing,5}  ({n.Source})");
    var held = snap.Holdings.Where(h => h.Held > 0).ToList();
    Console.WriteLine(held.Count == 0 ? "  Guardian items held: none"
        : "  Guardian items held: " + string.Join(", ", held.Select(h => $"{h.DisplayName} {h.Held}")));
    Console.WriteLine($"  Guardian sites recorded: {snap.Sites.Count}; obelisk data positions (live only): {snap.Scans.Count}");
    foreach (var site in snap.Sites.Take(5))
        Console.WriteLine($"    {site.Name} · {site.Body} · {EDNexus.Core.Surface.SurfaceCoordinates.Format(site.Latitude, site.Longitude, 3)}");
}

static void PrintSession(SessionLedger ledger, CommanderState s, ExobiologyTracker exobio)
{
    var l = ledger.Snapshot;
    Console.WriteLine();
    Console.WriteLine("======== Session ledger ========");
    if (l.Session is not { } session)
    {
        Console.WriteLine("  No session (no LoadGame in the replayed journal).");
        return;
    }

    var state = l.InProgress ? "in progress"
        : session.HasEnded ? $"ended ({session.EndReason}) {session.EndedAt!.Value.LocalDateTime:yyyy-MM-dd HH:mm}"
        : $"idle since {session.LastActivityAt.LocalDateTime:yyyy-MM-dd HH:mm} (not the current session)";
    Console.WriteLine($"  Session   : #{session.Number}, {session.StartedAt.LocalDateTime:yyyy-MM-dd HH:mm}, {state}");
    Console.WriteLine($"  Duration  : {SessionFormat.Duration(session.Duration)}  (active {SessionFormat.Duration(l.ActiveTime)})");
    Console.WriteLine($"  Earned    : {SessionFormat.Credits(l.Earned)}");
    Console.WriteLine($"  Spent     : {SessionFormat.Credits(l.Spent)}");
    Console.WriteLine($"  Net       : {SessionFormat.Credits(l.Net)}");
    Console.WriteLine($"  Per hour  : {SessionFormat.PerHour(l.NetPerHour) ?? "(not enough active time)"}");
    Console.WriteLine($"  Invested  : {SessionFormat.Credits(l.Invested)}  (not in the net)");
    if (l.TopActivity is { } top) Console.WriteLine($"  Top       : {top.Category.DisplayName()} ({SessionFormat.Credits(top.Total)})");
    if (l.BiggestPayout is { } big) Console.WriteLine($"  Biggest   : {SessionFormat.Credits(big.Amount)} ({big.Event}{(big.Detail is null ? "" : ": " + big.Detail)})");

    Console.WriteLine("  --- by category ---");
    foreach (var c in l.Categories)
        Console.WriteLine($"      {c.Category.DisplayName(),-20} {SessionFormat.Credits(c.Total),20}  {c.Lines,4} lines"
                          + (c.Category.IsEarning() ? $"  active {SessionFormat.Duration(c.ActiveTime)}, {SessionFormat.PerHour(c.PerHour) ?? "no rate"}" : ""));
    if (l.For(LedgerCategory.Exobiology) is { } exo)
        Console.WriteLine($"  Exobiology check: ledger {exo.Total:N0} vs ExobiologyTracker.Session.SoldValue {exobio.Session.SoldValue:N0}");

    // Reconciliation against the balance: the ledger counts causes, the balance also moves for transfers,
    // cargo still held, investment and anything the ledger does not model.
    if (session.OpeningBalance is long opening)
    {
        var delta = s.Balance - opening;
        Console.WriteLine("  --- reconciliation ---");
        Console.WriteLine($"      Balance at LoadGame       {opening,20:N0}");
        Console.WriteLine($"      Balance now               {s.Balance,20:N0}  (last LoadGame/Status seen)");
        Console.WriteLine($"      Change in balance         {delta,20:N0}");
        Console.WriteLine($"      Net                       {l.Net,20:N0}");
        Console.WriteLine($"      - invested                {l.Invested,20:N0}");
        Console.WriteLine($"      - cargo bought, unsold    {l.CargoOutlay,20:N0}");
        Console.WriteLine($"      + own-carrier transfers   {l.OwnCarrierTransfers,20:N0}");
        Console.WriteLine($"      = expected change         {l.ExpectedBalanceChange,20:N0}");
        Console.WriteLine($"      Unexplained               {delta - l.ExpectedBalanceChange,20:N0}");
    }

    Console.WriteLine("  --- summary text ---");
    foreach (var line in SessionFormat.SummaryLines(l))
        Console.WriteLine("      " + line);
}

// The Fleet carrier card as text, with the route the app saved (read-only) walked from where the carrier is.
void PrintCarrier()
{
    carrierRoute.SetRoute(CarrierSummary.SavedRoute());
    CarrierSummary.Print(Console.Out, state, carrierFinance, carrierOrders, carrierCargo, carrierRoute,
        CarrierSummary.LowBalanceWeeks(), DateTimeOffset.UtcNow);
}

/// <summary>
/// The Powerplay pledge (power, rank, merits, progress to the next rank), the merits tallied this
/// session and this cycle by activity, and the current system's Powerplay state.
/// </summary>
static void PrintFactions(FactionInfluenceTracker tracker, bool online)
{
    Console.WriteLine();
    Console.WriteLine("======== Factions ========");
    if (tracker.Current is not { } snap)
    {
        Console.WriteLine("  No system in this journal.");
        return;
    }
    Console.WriteLine($"  System        : {snap.SystemName}");
    if (snap.ControllingFaction is { } c) Console.WriteLine($"  Controlling   : {c}");
    if (snap.JournalAt is { } at) Console.WriteLine($"  Journal as of : {at:yyyy-MM-dd HH:mm} UTC");
    if (snap.TrendSince is { } since) Console.WriteLine($"  Trend since   : {since:yyyy-MM-dd HH:mm} UTC");
    var bgs = snap.EliteBgs switch
    {
        EliteBgsLookupStatus.Off => online ? "off" : "off (pass --elitebgs to look the system up)",
        EliteBgsLookupStatus.Found => snap.EliteBgsUpdatedAt is { } u ? $"found (updated {u:yyyy-MM-dd HH:mm} UTC)" : "found",
        EliteBgsLookupStatus.Unavailable => $"UNAVAILABLE ({snap.EliteBgsError})",
        var other => other.ToString(),
    };
    Console.WriteLine($"  EliteBGS      : {bgs}");
    if (snap.Factions.Count == 0) Console.WriteLine("  No factions reported here.");
    foreach (var f in snap.Factions)
    {
        var infl = f.Influence is { } i ? i.ToString("P1", CultureInfo.InvariantCulture) : "?";
        var change = f.InfluenceChange is { } d ? $" ({d * 100:+0.0;-0.0;0.0})" : "";
        var states = new List<string>();
        if (f.Active.Count > 0) states.Add(string.Join(",", f.Active.Select(x => x.Key)));
        if (f.Pending.Count > 0) states.Add("pending " + string.Join(",", f.Pending.Select(x => x.Key)));
        if (f.Recovering.Count > 0) states.Add("recovering " + string.Join(",", f.Recovering.Select(x => x.Key)));
        Console.WriteLine($"  {(f.IsControlling ? "*" : " ")} {f.Name,-40} {infl,7}{change,-8} [{f.Source}] {string.Join("; ", states)}");
    }
    foreach (var cf in snap.Conflicts)
        Console.WriteLine($"  Conflict      : {cf.WarType} {cf.Status}: {cf.Faction1} ({cf.Faction1Days ?? 0}) vs {cf.Faction2} ({cf.Faction2Days ?? 0})");
}

static void PrintPowerplay(CommanderState s, PowerplayTracker tracker)
{
    Console.WriteLine();
    Console.WriteLine("======== Powerplay ========");
    if (s.PowerplayPower is not { Length: > 0 } power)
    {
        Console.WriteLine("  Not pledged (no Powerplay event in this journal).");
    }
    else
    {
        Console.WriteLine($"  Power         : {power}");
        if (s.PowerplayRank is int rank) Console.WriteLine($"  Rank          : {rank}");
        if (s.PowerplayMerits is long merits) Console.WriteLine($"  Merits        : {merits:N0}");
        // Progress needs both: after a defection either can be unknown, and zero would be a guess.
        if (s.PowerplayRank is int r && s.PowerplayMerits is long m
            && PowerplayRankTable.Default.Progress(r, m) is { NextRank: int next } progress)
            Console.WriteLine($"  Next rank     : {next} at {progress.NextRankMerits:N0} ({progress.MeritsToNext:N0} to go, {progress.Fraction:P0} through rank {r})");
        if (s.PowerplayPledgedSince is { } since)
        {
            var pledged = s.LastUpdated > since ? s.LastUpdated - since : TimeSpan.Zero;
            Console.WriteLine($"  Pledged       : {(int)pledged.TotalDays}d {pledged.Hours}h (since {since:yyyy-MM-dd})");
        }
    }

    var summary = tracker.Summary();
    Console.WriteLine($"  Cycle         : {summary.CycleStart:yyyy-MM-dd HH:mm} UTC -> {summary.NextTick:yyyy-MM-dd HH:mm} UTC ({(int)summary.UntilTick.TotalDays}d {summary.UntilTick.Hours}h left)");
    Console.WriteLine($"  This cycle    : {summary.CycleMerits:N0} merits");
    foreach (var t in summary.Cycle) Console.WriteLine($"    {t.Activity,-16}{t.Merits,8:N0}");
    Console.WriteLine($"  This session  : {summary.SessionMerits:N0} merits (live events only)");
    foreach (var t in summary.Session) Console.WriteLine($"    {t.Activity,-16}{t.Merits,8:N0}");

    if (s.SystemPowerplay is { } sys)
    {
        Console.WriteLine($"  System        : {s.StarSystem}");
        if (sys.ControllingPower is { } c) Console.WriteLine($"    Controlling : {c}");
        if (sys.Powers.Count > 0) Console.WriteLine($"    Powers      : {string.Join(", ", sys.Powers)}");
        if (sys.State is { } st) Console.WriteLine($"    State       : {st}");
        if (sys.ControlProgress is double cp) Console.WriteLine($"    Control     : {cp:P1}");
        if (sys.Reinforcement is long r) Console.WriteLine($"    Reinforce   : {r:N0}");
        if (sys.Undermining is long u) Console.WriteLine($"    Undermine   : {u:N0}");
        foreach (var conflict in sys.Conflicts) Console.WriteLine($"    Conflict    : {conflict.Power} {conflict.Progress:P1}");
    }
    else
    {
        Console.WriteLine($"  System        : {s.StarSystem ?? "unknown"} (no Powerplay data)");
    }
}

/// <summary>A clock stopped at one moment, for <c>--powerplay-at</c>.</summary>
sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
