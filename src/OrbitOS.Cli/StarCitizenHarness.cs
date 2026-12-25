using System.Globalization;
using StarCitizen.Community.Uex;
using StarCitizen.Community.Wiki;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.Cli;

/// <summary>
/// EXPERIMENTAL Star Citizen harness behind OrbitOS.Cli: <c>[--sc-log &lt;Game.log&gt;] [--watch] [--events]</c>,
/// <c>--sc-telemetry [port] [s] [--dump &lt;file&gt;]</c> for the live telemetry stream,
/// plus the community-data lookups <c>--sc-ship &lt;name&gt;</c> and <c>--sc-trade [scu] [budget] [--from &lt;place&gt;]</c>.
/// A leading <c>--sc</c> (from the old <c>EDNexus.Cli --sc</c> mode) is accepted and ignored.
/// Replays a Game.log (auto-detected, or the given path / a logbackups file) into a
/// <see cref="StarCitizenSession"/> and prints it; <c>--watch</c> then follows the live file.
/// Read-only and offline: it opens the text file the game writes and nothing else.
/// </summary>
internal static class StarCitizenHarness
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (Array.IndexOf(args, "--sc-telemetry") is var ti and >= 0) return await TelemetryAsync(args, ti);
        if (Array.IndexOf(args, "--sc-ship") is var si and >= 0) return await ShipAsync(args, si);
        if (Array.IndexOf(args, "--sc-trade") is var tri and >= 0) return await TradeAsync(args, tri);
        string? path = null;
        var i = Array.IndexOf(args, "--sc-log");
        if (i >= 0)
        {
            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("Usage error: --sc-log needs a Game.log path.");
                return 2;
            }
            path = args[i + 1];
        }
        path ??= GameLogPaths.Resolve();
        if (path is null || !File.Exists(path))
        {
            Console.Error.WriteLine("Could not locate Star Citizen's Game.log.");
            Console.Error.WriteLine($"Set {GameLogPaths.OverrideEnvVar} or pass --sc-log <path>.");
            return 1;
        }

        var printEvents = args.Contains("--events");
        Console.WriteLine($"Game.log: {path}");
        var session = new StarCitizenSession();
        var tailer = new GameLogTailer(path);
        var replayed = tailer.Poll();
        foreach (var e in replayed)
        {
            session.Apply(e);
            if (printEvents) Console.WriteLine(Describe(e));
        }
        Console.WriteLine($"Replayed {replayed.Count} events.");
        Print(session);

        if (!args.Contains("--watch")) return 0;

        Console.WriteLine("Watching for new lines (Ctrl+C to stop)...");
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        try
        {
            await tailer.RunAsync(e =>
            {
                if (tailer.SessionRestarted) Console.WriteLine("-- new Game.log (game relaunched) --");
                session.Apply(e);
                Console.WriteLine(Describe(e));
            }, TimeSpan.FromSeconds(1), cts.Token);
        }
        catch (OperationCanceledException) { }
        Print(session);
        return 0;
    }

    /// <summary>Environment variable holding the telemetry passphrase for the CLI.</summary>
    private const string PassphraseEnvVar = "STARCITIZEN_TELEMETRY_PASSPHRASE";

    /// <summary>
    /// The passphrase from <c>--sc-passphrase &lt;p&gt;</c>, else <see cref="PassphraseEnvVar"/>, else the newest
    /// game profile next to the detected Game.log.
    /// </summary>
    private static ScTelemetryPassphrase? CliPassphrase(string[] args)
    {
        var at = Array.IndexOf(args, "--sc-passphrase");
        if (at >= 0 && at + 1 < args.Length) return ScTelemetryPassphrase.Parse(args[at + 1]);
        if (ScTelemetryPassphrase.Parse(Environment.GetEnvironmentVariable(PassphraseEnvVar)) is { } env) return env;
        var roots = GameLogPaths.Candidates().Select(Path.GetDirectoryName).OfType<string>().Where(Directory.Exists);
        return ScPassphraseLocator.Find(roots);
    }

    /// <summary>
    /// <c>--sc-telemetry [port] [seconds] [--sc-passphrase p] [--dump file]</c>: probe 127.0.0.1:port (default 2942)
    /// for the game's gRPC telemetry, then stream for a while (default 15 s) printing a summary each second. With
    /// <c>--dump</c>, every raw frame is also written to the file as one proto3 JSON object per line (the format of
    /// the test fixtures). The dump holds your handle, location and balance; it stays where you write it. Exit 0
    /// when the game answered, 1 otherwise, 2 on a usage error.
    /// </summary>
    private static async Task<int> TelemetryAsync(string[] args, int at)
    {
        var port = at + 1 < args.Length && int.TryParse(args[at + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : ScTelemetryProbe.DefaultPort;
        var seconds = at + 2 < args.Length && int.TryParse(args[at + 2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sec) ? sec : 15;
        string? dumpPath = null;
        var di = Array.IndexOf(args, "--dump");
        if (di >= 0)
        {
            if (di + 1 >= args.Length || args[di + 1].StartsWith("--", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("Usage error: --dump needs a file path.");
                return 2;
            }
            dumpPath = args[di + 1];
        }
        var passphrase = CliPassphrase(args);
        Console.WriteLine($"Probing Star Citizen telemetry at {ScTelemetryProbe.DefaultHost}:{port} ({(passphrase is null ? "no passphrase" : "with passphrase")}) ...");
        var result = await ScTelemetryProbe.ProbeAsync(ScTelemetryProbe.DefaultHost, port, TimeSpan.FromSeconds(3), passphrase: passphrase);
        Console.WriteLine($"Probe: {result}");
        if (result == ScProbeResult.StarCitizenNeedsPassphrase)
            Console.WriteLine("  " + ScTelemetryPassphrase.Hint + $" Pass it with --sc-passphrase or {PassphraseEnvVar}.");
        if (result != ScProbeResult.StarCitizen) return 1;

        var client = new ScTelemetryClient(ScTelemetryProbe.DefaultHost, port, () => passphrase);
        client.StatusChanged += st => Console.WriteLine($"  status: {st}{(client.LastError is { } e ? " - " + e : "")}");
        client.StaleChanged += stale => Console.WriteLine(stale ? "  STALE: the game stopped sending new frames" : "  live again");
        await using var dump = dumpPath is null ? null : new StreamWriter(dumpPath, append: false);
        var dumped = 0L;
        if (dump is not null)
        {
            var formatter = new Google.Protobuf.JsonFormatter(Google.Protobuf.JsonFormatter.Settings.Default);
            client.FrameReceived += frame =>
            {
                var line = formatter.Format(frame);
                lock (dump) { dump.WriteLine(line); dumped++; }
            };
            Console.WriteLine($"  dumping frames to {Path.GetFullPath(dumpPath!)}");
        }
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var run = client.RunAsync(cts.Token);
        var alerts = new ScAlertMonitor();
        var earnings = new ScEarningsTracker();
        while (!cts.IsCancellationRequested)
        {
            try { await Task.Delay(1000, cts.Token); } catch (OperationCanceledException) { break; }
            var s = client.Snapshot;
            if (s.Frames > 0)
            {
                foreach (var alert in alerts.Update(s)) Console.WriteLine($"  ALERT {(alert.Critical ? "!" : " ")} {alert.Kind}: {alert.Text}");
                if (s.Actor is { } act) earnings.ObserveBalance(act.Balance, s.ReceivedAt);
            }
            Console.WriteLine("  " + Summary(s));
        }
        await run;
        if (dump is not null) lock (dump) Console.WriteLine($"  wrote {dumped} frames to {dumpPath}");
        if (earnings.StartBalance is { } start)
            Console.WriteLine($"  balance: {start.ToString("N0", CultureInfo.InvariantCulture)} -> {earnings.Balance!.Value.ToString("N0", CultureInfo.InvariantCulture)} aUEC " +
                              $"(net {earnings.Net.ToString("+#,0;-#,0;0", CultureInfo.InvariantCulture)})");
        if (alerts.Active.Count > 0) Console.WriteLine($"  active alerts: {string.Join(", ", alerts.Active.Select(a => a.Kind))}");
        return 0;
    }

    /// <summary>One line per second: frame count, game state, character, vehicle and quantum, last event.</summary>
    private static string Summary(ScTelemetrySnapshot s)
    {
        var v = s.Vehicle;
        var a = s.Actor;
        var game = s.Game is { } g
            ? $"{g.State}{(g.MenuOpen ? " (menu)" : "")}{(g.Debug is { } d ? $" {d.Fps:0} fps{(d.Network is { } n ? $" {n.PingMs:0} ms" : "")}{(d.ShardName is { } sh ? " " + sh : "")}" : "")} "
            : "";
        var actor = a is null ? "actor -  " :
            $"aUEC {a.Balance:N0} hp {a.Health?.Fraction:P0} o2 {a.Oxygen?.Fraction:P0} {a.Locomotion}" +
            (a.OperatorMode is { } op ? $" [{op}]" : "") +
            (a.Location is { } loc ? $" @ {loc.Path}{(loc.Jurisdiction is { } j ? $" ({j.Name})" : "")}{(loc.ArmisticeZone ? " armistice" : "")}" : "") +
            (a.CrimeStat > 0 ? $" CS{a.CrimeStat}" : "") +
            (a.TrackedContract is { } c ? $" contract r{c.Revision}: {c.Details?.Title ?? "(details pending)"}" : "") + " ";
        var vehicle = v is null ? "| no vehicle" :
            $"| {v.Name} ({v.ClassName}) hull {v.Health:P0} shd {v.Shields:P0} spd {v.SpeedKmh:N0} km/h alt {v.Altitude:N0} hdg {v.Heading:0} H2 {v.HydrogenFuel:P0} QT {v.QuantumFuel:P0} {v.MasterMode}{(v.MasterModeSpooled == true ? " spooled" : "")} gear {v.Gear}{(v.PowerGroups?.Off() is { Count: > 0 } off ? " off: " + string.Join("/", off) : "")}" +
            (v.QuantumTravel is { State: not (ScQuantumState.Unknown or ScQuantumState.Idle or ScQuantumState.Off) } q
                ? $" | quantum {q.State}{(q.Destination is { } dest ? " to " + dest.Name : "")}{(q.EtaSeconds is { } eta ? $" eta {eta:0}s" : "")}"
                : "") +
            (v.Warnings.Count > 0 ? " | lights " + string.Join(",", v.Warnings.Keys) : "");
        return string.Create(CultureInfo.InvariantCulture,
            $"frames {s.Frames,6}{(s.IsStale ? " STALE" : "")}  {game}{actor}{vehicle}{(s.LastEvents.Count > 0 ? $" | last event: {s.LastEvents[^1]}" : "")}");
    }

    /// <summary>
    /// <c>--sc-ship &lt;name or class&gt;</c>: look a vehicle up on the Star Citizen Wiki API and print its specs.
    /// Accepts a display name ("Cutlass Black") or a telemetry class name ("DRAK_Cutlass_Black"). Network, one
    /// to three GETs. Exit 0 when found, 1 when not, 2 on a usage error.
    /// </summary>
    private static async Task<int> ShipAsync(string[] args, int at)
    {
        var words = args.Skip(at + 1).TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        if (words.Count == 0)
        {
            Console.Error.WriteLine("Usage error: --sc-ship needs a vehicle name or class name.");
            return 2;
        }
        var name = string.Join(' ', words);
        using var wiki = new ScWikiClient();
        var s = await wiki.GetVehicleAsync(name);
        if (s is null)
        {
            Console.WriteLine($"No vehicle found for \"{name}\" (or api.star-citizen.wiki is unreachable).");
            return 1;
        }

        static string N(double? v, string unit = "") => v is null ? "unknown" : v.Value.ToString("N0", CultureInfo.InvariantCulture) + unit;
        static string D(double? v, string unit = "") => v is null ? "unknown" : v.Value.ToString("0.##", CultureInfo.InvariantCulture) + unit;
        Console.WriteLine($"{s.Name}  ({s.ClassName ?? "class unknown"})");
        Console.WriteLine($"  Manufacturer : {s.Manufacturer ?? "unknown"}{(s.ManufacturerCode is null ? "" : $" [{s.ManufacturerCode}]")}");
        var role = string.Join(" / ", new[] { s.Career, s.Role, s.Focus }.Where(x => x is not null).Distinct(StringComparer.OrdinalIgnoreCase));
        Console.WriteLine($"  Role         : {(role.Length > 0 ? role : "unknown")}");
        Console.WriteLine($"  Size         : {(s.SizeClass?.ToString(CultureInfo.InvariantCulture) ?? "?")}{(s.Size is null ? "" : $" ({s.Size})")}");
        Console.WriteLine($"  Crew         : {s.CrewMin?.ToString(CultureInfo.InvariantCulture) ?? "?"}-{s.CrewMax?.ToString(CultureInfo.InvariantCulture) ?? "?"}");
        Console.WriteLine($"  Cargo        : {D(s.CargoScu, " SCU")}");
        Console.WriteLine($"  Speed        : SCM {N(s.ScmSpeed, " m/s")}, max {N(s.MaxSpeed, " m/s")}");
        Console.WriteLine($"  Fuel         : quantum {D(s.QuantumFuelCapacity)}, hydrogen {D(s.HydrogenFuelCapacity)}");
        Console.WriteLine($"  Shields      : {N(s.ShieldHp, " HP")}");
        Console.WriteLine($"  Hull         : {N(s.HullHp, " HP")}");
        if (s.PriceAuec is not null) Console.WriteLine($"  Price        : {N(s.PriceAuec, " aUEC")} (cheapest listed in-game)");
        if (s.MsrpUsd is not null) Console.WriteLine($"  Pledge       : ${N(s.MsrpUsd)}{(s.PledgeUrl is null ? "" : "  " + s.PledgeUrl)}");
        else if (s.PledgeUrl is not null) Console.WriteLine($"  Pledge       : {s.PledgeUrl}");
        if (s.GameVersion is not null) Console.WriteLine($"  Data version : {s.GameVersion}");
        Console.WriteLine("  Source: Star Citizen Wiki API (api.star-citizen.wiki)");
        return 0;
    }

    /// <summary>
    /// <c>--sc-trade [scu] [budget] [--from &lt;place&gt;]</c>: fetch every UEX commodity price (one GET) and print the most
    /// profitable single-hop buy-then-sell runs for that hold (default 96 SCU) and budget (default 100,000 aUEC),
    /// then the looping route from <c>--from</c> (place names outermost first, separated by <c>&gt;</c>).
    /// An optional UEX app token is read from <c>UEX_API_TOKEN</c>. Exit 0 with routes, 1 with none.
    /// </summary>
    private static async Task<int> TradeAsync(string[] args, int at)
    {
        var scu = at + 1 < args.Length && int.TryParse(args[at + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) && c > 0 ? c : 96;
        var budget = at + 2 < args.Length && double.TryParse(args[at + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && b > 0 ? b : 100_000;
        using var uex = new UexClient(Environment.GetEnvironmentVariable("UEX_API_TOKEN"));
        var prices = await uex.GetAllCommodityPricesAsync();
        if (prices.Count == 0)
        {
            Console.WriteLine("No prices from UEX (api.uexcorp.uk unreachable or returned nothing).");
            return 1;
        }
        var routes = UexTradeAdvisor.BestRoutes(prices, scu, budget, top: 10);
        Console.WriteLine($"Top trade runs for {scu} SCU and {budget.ToString("N0", CultureInfo.InvariantCulture)} aUEC ({prices.Count} UEX price rows):");
        if (routes.Count == 0)
        {
            Console.WriteLine("  none profitable.");
            return 1;
        }
        var i = 0;
        foreach (var r in routes)
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  {++i,2}. {r.CommodityName}: {r.Scu} SCU  buy {r.BuyTerminal.TerminalName} @ {r.BuyPrice:N0}  ->  sell {r.SellTerminal.TerminalName} @ {r.SellPrice:N0}   profit {r.Profit:N0} aUEC (cost {r.Investment:N0})"));
        var from = Array.IndexOf(args, "--from") is var f and >= 0 && f + 1 < args.Length
            ? args[f + 1].Split('>', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [];
        var illegal = (await uex.GetCommoditiesAsync()).Where(c => c.IsIllegal).Select(c => c.Id).ToHashSet();
        var plan = UexRoutePlanner.Plan(prices, await uex.GetTerminalsAsync(),
            new UexRouteRequest(scu, budget) { Location = from, ExcludedCommodities = illegal });
        Console.WriteLine($"Route from {(from.Length == 0 ? "anywhere" : string.Join(" > ", from))} (legal goods, one star system):");
        if (plan is null) Console.WriteLine("  none profitable.");
        else
        {
            Console.WriteLine(plan.TravelTo is { } to ? $"  Jump to {to.PlaceName} ({to.BodyName})" : $"  Start at {plan.Origin!.PlaceName}");
            foreach (var leg in plan.LeadIn) PrintLeg(leg);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Loop, {plan.LoopProfit:N0} aUEC a lap:"));
            foreach (var leg in plan.Loop) PrintLeg(leg);
        }
        Console.WriteLine("  Source: UEX Corp (uexcorp.space). Community-reported prices; verify in game.");
        return 0;
    }

    private static void PrintLeg(UexRouteLeg leg) => Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"    {leg.From.PlaceName} -> {leg.To.PlaceName}: {(leg.CommodityName is null ? "empty" : $"{leg.Scu} SCU {leg.CommodityName} @ {leg.BuyPrice:N0} -> {leg.SellPrice:N0}, profit {leg.Profit:N0} aUEC")}"));

    private static void Print(StarCitizenSession s)
    {
        static string YesNo(bool? b) => b is null ? "unknown" : b.Value ? "yes" : "no";
        Console.WriteLine();
        Console.WriteLine("== Star Citizen session (EXPERIMENTAL) ==");
        Console.WriteLine($"  Handle:        {s.Handle ?? "?"}");
        Console.WriteLine($"  Build:         {s.GameVersion ?? "?"} ({s.Channel ?? "?"})");
        Console.WriteLine($"  Shard:         {s.Shard ?? "-"} (region {ScNames.ShardRegion(s.Shard)})");
        Console.WriteLine($"  In universe:   {(s.InUniverse ? "yes" : "no")}");
        Console.WriteLine($"  Telemetry:     {s.TelemetryAddress ?? "not announced in this log"}");
        Console.WriteLine($"  Started:       {s.StartedAt?.ToString("u", CultureInfo.InvariantCulture) ?? "?"}  last event {s.LastEventAt?.ToString("u", CultureInfo.InvariantCulture) ?? "?"}");
        Console.WriteLine($"  Location:      {(s.Location is null ? "-" : ScNames.Location(s.Location))}");
        Console.WriteLine($"  Jurisdiction:  {s.Jurisdiction ?? "-"}");
        Console.WriteLine($"  Armistice:     {YesNo(s.InArmistice)}   Monitored: {YesNo(s.InMonitoredSpace)}   Private property: {YesNo(s.OnPrivateProperty)}");
        Console.WriteLine($"  Ship:          {(s.CurrentShip is null ? "(not piloting)" : ScNames.Ship(s.CurrentShip))}{(s.LastShip is null ? "" : $"   last flown: {ScNames.Ship(s.LastShip)}")}");
        Console.WriteLine($"  Quantum:       {s.QuantumJumps} jumps{(s.QuantumDestination is null ? "" : $", heading to {s.QuantumDestination}")}");
        Console.WriteLine($"  Contracts:     {s.ActiveContracts.Count} active, {s.ContractsCompleted} completed, {s.ContractsFailed} failed/abandoned");
        foreach (var c in s.ActiveContracts.Values)
        {
            Console.WriteLine($"    - {c.Title}");
            foreach (var (o, done) in c.Objectives) Console.WriteLine($"        [{(done ? "x" : " ")}] {o}");
        }
        if (s.Blueprints.Count > 0) Console.WriteLine($"  Blueprints:    {string.Join(", ", s.Blueprints)}");
        Console.WriteLine($"  aUEC:          +{s.FundsReceived.ToString("N0", CultureInfo.InvariantCulture)} received, -{s.ShopSpend.ToString("N0", CultureInfo.InvariantCulture)} spent in shops ({s.Purchases.Count} purchases)");
        Console.WriteLine($"  Crime:         {(s.Crimes.Count == 0 ? "none" : string.Join(", ", s.Crimes))}  (CrimeStat change {s.CrimeStatDelta:+0;-0;0})");
        Console.WriteLine($"  Injuries:      {(s.Injuries.Count == 0 ? "none" : string.Join(", ", s.Injuries.Select(kv => $"{kv.Key}: {kv.Value}")))}");
        Console.WriteLine($"  Deaths:        {s.Deaths}");
        Console.WriteLine($"  Party online:  {(s.Party.Count == 0 ? "-" : string.Join(", ", s.Party))}");
    }

    private static string Describe(GameLogEvent e)
        => $"{e.Timestamp.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}  {e.GetType().Name,-24} {Detail(e)}";

    private static string Detail(GameLogEvent e) => e switch
    {
        LocationChanged l => ScNames.Location(l.Location),
        ShipControlChanged s => $"{(s.Boarded ? "boarded" : "left")} {ScNames.Ship(s.Ship)}",
        QuantumTargetSelected q => $"{q.Destination} ({ScNames.Ship(q.Ship)})",
        ContractUpdated c => $"{c.Change}: {c.Title}",
        ObjectiveUpdated o => $"{(o.Completed ? "done" : "new")}: {o.Objective}",
        HudNotification n => n.Text.Replace('\n', ' '),
        // Records print as "Name { Timestamp = ..., A = b }": keep just the payload fields.
        _ => System.Text.RegularExpressions.Regex.Replace(e.ToString(), @"^[^{]*\{ Timestamp = [^,}]*,? ?|\s*\}$", ""),
    };
}
