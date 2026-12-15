using System.Globalization;
using StarCitizen.GameLog;
using StarCitizen.Telemetry;

namespace EDNexus.Cli;

/// <summary>
/// EXPERIMENTAL Star Citizen mode for the harness: <c>--sc [--sc-log &lt;Game.log&gt;] [--watch] [--events]</c>.
/// Replays a Game.log (auto-detected, or the given path / a logbackups file) into a
/// <see cref="StarCitizenSession"/> and prints it; <c>--watch</c> then follows the live file.
/// Read-only and offline: it opens the text file the game writes and nothing else.
/// </summary>
internal static class StarCitizenHarness
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (Array.IndexOf(args, "--sc-telemetry") is var ti and >= 0) return await TelemetryAsync(args, ti);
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

    /// <summary>
    /// <c>--sc --sc-telemetry [port] [seconds]</c>: probe 127.0.0.1:port (default 2942) for the game's gRPC
    /// telemetry, then stream for a while (default 15 s) printing a summary each second. Exit 0 when the
    /// game answered, 1 otherwise.
    /// </summary>
    private static async Task<int> TelemetryAsync(string[] args, int at)
    {
        var port = at + 1 < args.Length && int.TryParse(args[at + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : ScTelemetryProbe.DefaultPort;
        var seconds = at + 2 < args.Length && int.TryParse(args[at + 2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sec) ? sec : 15;
        Console.WriteLine($"Probing Star Citizen telemetry at {ScTelemetryProbe.DefaultHost}:{port} ...");
        var result = await ScTelemetryProbe.ProbeAsync(ScTelemetryProbe.DefaultHost, port, TimeSpan.FromSeconds(3));
        Console.WriteLine($"Probe: {result}");
        if (result != ScProbeResult.StarCitizen) return 1;

        var client = new ScTelemetryClient(ScTelemetryProbe.DefaultHost, port);
        client.StatusChanged += st => Console.WriteLine($"  status: {st}");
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
            var v = s.Vehicle;
            var a = s.Actor;
            Console.WriteLine($"  frames {s.Frames,6}  " +
                (a is null ? "actor -  " : $"aUEC {a.Balance:N0} hp {a.Health?.Fraction:P0} o2 {a.Oxygen?.Fraction:P0} {a.Locomotion} ") +
                (v is null ? "| no vehicle" : $"| {v.Name} ({v.ClassName}) hull {v.Health:P0} shd {v.Shields:P0} spd {v.Speed:N0} alt {v.Altitude:N0} hdg {v.Heading:0} H2 {v.HydrogenFuel:P0} QT {v.QuantumFuel:P0} {v.MasterMode}{(v.MasterModeSpooled == true ? " spooled" : "")} gear {v.Gear}{(v.PowerGroups?.Off() is { Count: > 0 } off ? " off: " + string.Join("/", off) : "")}") +
                (s.LastEvents.Count > 0 ? $" | last event: {s.LastEvents[^1]}" : ""));
        }
        await run;
        if (earnings.StartBalance is { } start)
            Console.WriteLine($"  balance: {start.ToString("N0", CultureInfo.InvariantCulture)} -> {earnings.Balance!.Value.ToString("N0", CultureInfo.InvariantCulture)} aUEC " +
                              $"(net {earnings.Net.ToString("+#,0;-#,0;0", CultureInfo.InvariantCulture)})");
        if (alerts.Active.Count > 0) Console.WriteLine($"  active alerts: {string.Join(", ", alerts.Active.Select(a => a.Kind))}");
        return 0;
    }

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
        Console.WriteLine($"  Deaths/kills:  {s.Deaths}/{s.Kills} (kills only logged by 4.0.2-4.3 clients)");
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
