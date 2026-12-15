using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace StarCitizen.GameLog;

/// <summary>
/// Turns Game.log lines into <see cref="GameLogEvent"/>s. Stateful only to stitch HUD notifications the
/// game writes over several physical lines (<c>Added notification "Party</c> / <c>NovaRider connected.: " [3]</c>),
/// so feed it every line of one file in order. Unknown lines yield nothing; nothing here throws on input.
/// </summary>
public sealed class GameLogParser
{
    private const RegexOptions Opts = RegexOptions.Compiled | RegexOptions.CultureInvariant;

    private static readonly Regex NotifFull = new(@"Added notification ""(?<text>.*?)"" \[\d+\]", Opts | RegexOptions.Singleline);
    private static readonly Regex NotifMission = new(@"MissionId: \[(?<id>[0-9a-fA-F-]{36})\]", Opts);
    private static readonly Regex Markup = new(@"<(/?)EM\d>|<[^>]{1,12}>", Opts);
    private static readonly Regex Handle = new(@"User Login Success - Handle\[(?<h>[^\]]+)\]", Opts);
    private static readonly Regex Nickname = new(@"nickname=""(?<h>[^""]+)""\s+playerGEID=", Opts);
    private static readonly Regex Shard = new(@"shard\[(?<s>[^\]]+)\]", Opts);
    private static readonly Regex FileVersion = new(@"^(?:File|Product)Version:\s*(?<v>[\d.]+)", Opts);
    private static readonly Regex Channel = new(@"[\\/](?<c>LIVE|PTU|EPTU|TECH-PREVIEW|HOTFIX)[\\/]Bin64", Opts | RegexOptions.IgnoreCase);
    private static readonly Regex LocationInventory = new(@"requested inventory for Location\[(?<l>[^\]]+)\]", Opts);
    private static readonly Regex QtSelected = new(@"selected point (?<d>\S+) as their destination", Opts);
    private static readonly Regex QtFuel = new(@"requested fuel calculation to destination (?<d>\S+)", Opts);
    private static readonly Regex QtShip = new(@"\| (?:NOT )?AUTH \| (?<s>[A-Za-z][A-Za-z0-9_]+?)_\d{6,}\[", Opts);
    private static readonly Regex ControlToken = new(@"(?<verb>releasing|granting|taking|acquiring)? ?control token for '(?<s>[A-Za-z][A-Za-z0-9_]+?)_\d{6,}'", Opts);
    private static readonly Regex EndMissionId = new(@"MissionId\[(?<id>[0-9a-fA-F-]{36})\]", Opts);
    private static readonly Regex EndMissionType = new(@"CompletionType\[(?<t>[^\]]+)\]", Opts);
    private static readonly Regex ShopBuy = new(@"shopName\[(?<shop>[^\]]+)\].*?client_price\[(?<price>[\d.]+)\].*?itemName\[(?<item>[^\]]+)\] quantity\[(?<qty>\d+)\]", Opts);
    private static readonly Regex ShopResp = new(@"shopName\[(?<shop>[^\]]+)\].*?result\[(?<r>\w+)\] type\[(?<t>\w+)\]", Opts);
    private static readonly Regex Dead = new(@"Actor '(?<a>[^']+)'(?:.*?to zone '(?<z>[^']+)')?", Opts);
    private static readonly Regex MedBedVehicle = new(@"vehicle name: (?<v>[^,]+)", Opts);
    private static readonly Regex Disconnect = new(@"cause=(?<c>\d+) reason=""(?<r>[^""]*)"".*?isRemote=(?<remote>\d)", Opts);
    private static readonly Regex Quit = new(@"CSystem::Quit invoked with - cause=\d+, reason=(?<r>[^,]+)", Opts);
    private static readonly Regex TelemetryService = new(@"^\[sc\.game\.telemetry\.v1\.GameTelemetryService\]:\s*(?<addr>[\w.:\[\]-]+)", Opts);
    private static readonly Regex Kill = new(
        @"CActor::Kill: '(?<victim>[^']+)' \[\d+\] in zone '(?<zone>[^']*)' killed by '(?<killer>[^']+)' \[\d+\] using '(?<weapon>[^']*)' \[Class [^\]]*\] with damage type '(?<dmg>[^']*)'", Opts);

    // Notification text recognisers (text already has markup stripped and the trailing ": " removed).
    private static readonly Regex Jurisdiction = new(@"^Entered (?<j>.+?) Jurisdiction$", Opts);
    private static readonly Regex Contract = new(@"^Contract (?<k>Offered|Shared|Accepted|Complete|Completed|Failed|Abandoned|Withdrawn): (?<t>.+)$", Opts);
    private static readonly Regex Objective = new(@"^(?<k>New Objective|Objective Complete): (?<t>.+)$", Opts);
    private static readonly Regex Crime = new(@"^Crime Committed: (?<c>.+)$", Opts);
    private static readonly Regex CrimeStat = new(@"^CrimeStat Rating (?<d>Increased|Decreased|Cleared)", Opts);
    private static readonly Regex Injury = new(@"^(?<sev>Minor|Moderate|Severe|Major) Injury Detected - (?<part>[^-]+?)(?: - Tier (?<tier>\d) Treatment Required)?\s*$", Opts);
    private static readonly Regex Blueprint = new(@"^Received Blueprint: (?<b>.+)$", Opts);
    private static readonly Regex Funds = new(@"^(?<from>.+?) has sent you:\s*(?<amt>[\d,]+) aUEC", Opts | RegexOptions.Singleline);
    private static readonly Regex Party = new(@"^Party\s+(?<who>\S+) (?<s>connected|disconnected)\.$", Opts | RegexOptions.Singleline);

    private const int MaxContinuationLines = 8;
    private StringBuilder? _pending;
    private DateTimeOffset _pendingTs;
    private int _pendingLines;
    private DateTimeOffset _lastTs = DateTimeOffset.MinValue;
    private GameLogEvent? _lastEmitted;
    private string? _lastHandle, _lastVersion;
    private (string Cause, string Reason, DateTimeOffset At)? _lastDisconnect;

    /// <summary>Feeds one physical line; returns the events it completes (usually zero or one).</summary>
    public IReadOnlyList<GameLogEvent> Feed(string rawLine)
    {
        var events = new List<GameLogEvent>(1);
        try
        {
            FeedCore(GameLogLine.Parse(rawLine), events);
            Deduplicate(events);
        }
        catch (Exception) when (events.Count == 0)
        {
            // Defensive: a recogniser must never take the reader down. Drop the line.
            _pending = null;
        }
        return events;
    }

    /// <summary>Emits whatever is still buffered (a notification cut off at end of file). Call at end of a replay.</summary>
    public IReadOnlyList<GameLogEvent> Flush()
    {
        var events = new List<GameLogEvent>(1);
        if (_pending is not null) EmitNotification(_pending.ToString(), _pendingTs, events);
        _pending = null;
        return events;
    }

    /// <summary>Forgets any partial notification (the file was truncated or replaced).</summary>
    public void Reset() { _pending = null; _lastTs = DateTimeOffset.MinValue; _lastEmitted = null; _lastHandle = null; _lastVersion = null; _lastDisconnect = null; }

    /// <summary>
    /// The live 4.10 log repeats some facts many times (the handle on every login/connection line, the
    /// version in two header lines, a disconnect logged by several subsystems). Keep a handle or version
    /// only when it changes, and drop an event identical to the one just emitted (same time included).
    /// </summary>
    private void Deduplicate(List<GameLogEvent> events)
    {
        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i];
            var drop = e switch
            {
                PlayerLoggedIn l when l.Handle == _lastHandle => true,
                GameVersionDetected v when v.Version == _lastVersion => true,
                _ => Equals(e, _lastEmitted),
            };
            if (drop) { events.RemoveAt(i--); continue; }
            if (e is PlayerLoggedIn pl) _lastHandle = pl.Handle;
            if (e is GameVersionDetected gv) _lastVersion = gv.Version;
            if (e is LogStarted) { _lastHandle = null; _lastVersion = null; _lastDisconnect = null; }
            _lastEmitted = e;
        }
    }

    private void FeedCore(GameLogLine line, List<GameLogEvent> events)
    {
        var ts = line.Timestamp ?? _lastTs;
        if (line.Timestamp is { } t) _lastTs = t;

        if (_pending is not null)
        {
            if (line.Level is null && !IsEcho(line))
            {
                _pending.Append('\n').Append(line.Text);
                _pendingLines++;
                var joined = _pending.ToString();
                if (NotifFull.IsMatch(joined))
                {
                    _pending = null;
                    EmitNotification(joined, _pendingTs, events);
                }
                else if (_pendingLines >= MaxContinuationLines)
                {
                    _pending = null; // runaway: give up on this one
                }
                return;
            }
            // A new tagged line arrived before the notification closed: drop the fragment.
            _pending = null;
        }

        if (line.Level is null)
        {
            HandleUntagged(line, ts, events);
            return;
        }

        var tag = line.Tag ?? "";
        var body = line.Body;
        switch (tag)
        {
            case "SHUDEvent_OnNotification":
                if (body.Contains("Added notification \"", StringComparison.Ordinal))
                {
                    if (NotifFull.IsMatch(body)) EmitNotification(body, ts, events);
                    else { _pending = new StringBuilder(body); _pendingTs = ts; _pendingLines = 0; }
                }
                return;
            case "Legacy login response":
                if (Handle.Match(body) is { Success: true } h) events.Add(new PlayerLoggedIn(ts, h.Groups["h"].Value));
                return;
            case "Join PU":
                if (Shard.Match(body) is { Success: true } s) events.Add(new JoinedShard(ts, s.Groups["s"].Value));
                return;
            case "Context Establisher Done":
                if (body.Contains("establisher=\"Network\"", StringComparison.Ordinal) && body.Contains("gamerules=\"SC_Default\"", StringComparison.Ordinal))
                    events.Add(new EnteredUniverse(ts));
                return;
            case "RequestLocationInventory":
                if (LocationInventory.Match(body) is { Success: true } l) events.Add(new LocationChanged(ts, l.Groups["l"].Value));
                return;
            case "Player Selected Quantum Target - Local":
            case "Player Selected Quantum Target - Server Routing":
                if (QtSelected.Match(body) is { Success: true } q) events.Add(new QuantumTargetSelected(ts, q.Groups["d"].Value, ShipOf(body)));
                return;
            case "Player Requested Fuel to Quantum Target - Server Routing":
            case "Player Requested Fuel to Quantum Target - Local":
                if (QtFuel.Match(body) is { Success: true } f) events.Add(new QuantumTargetSelected(ts, f.Groups["d"].Value, ShipOf(body)));
                return;
            case "Quantum Drive Arrived - Arrived at Final Destination":
                events.Add(new QuantumArrived(ts, ShipOf(body)));
                return;
            case "Vehicle Control Flow":
                if (ControlToken.Match(body) is { Success: true } c && !IsJunkVehicle(c.Groups["s"].Value))
                    events.Add(new ShipControlChanged(ts, c.Groups["s"].Value, c.Groups["verb"].Value != "releasing"));
                return;
            case "EndMission":
                if (EndMissionId.Match(body) is { Success: true } id)
                    events.Add(new MissionEnded(ts, id.Groups["id"].Value,
                        EndMissionType.Match(body) is { Success: true } et ? et.Groups["t"].Value : "Unknown"));
                return;
            case "CEntityComponentShopUIProvider::SendShopBuyRequest":
                if (ShopBuy.Match(body) is { Success: true } b
                    && decimal.TryParse(b.Groups["price"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var price)
                    && int.TryParse(b.Groups["qty"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var qty))
                    events.Add(new ShopPurchaseRequested(ts, b.Groups["shop"].Value, b.Groups["item"].Value, qty, price));
                return;
            case "CEntityComponentShopUIProvider::RmShopFlowResponse":
                if (ShopResp.Match(body) is { Success: true } r)
                    events.Add(new ShopResult(ts, r.Groups["shop"].Value,
                        string.Equals(r.Groups["r"].Value, "Success", StringComparison.OrdinalIgnoreCase), r.Groups["t"].Value));
                return;
            case "[ActorState] Dead":
                if (Dead.Match(body) is { Success: true } d)
                    events.Add(new PlayerDied(ts, d.Groups["a"].Value, d.Groups["z"].Success ? d.Groups["z"].Value : null));
                return;
            case "MED BED HEAL":
                if (body.Contains("Success", StringComparison.Ordinal))
                    events.Add(new MedBedHealed(ts, MedBedVehicle.Match(body) is { Success: true } v ? v.Groups["v"].Value.Trim() : null));
                return;
            case "Actor Death":
                if (Kill.Match(body) is { Success: true } k)
                    events.Add(new ActorKilled(ts, k.Groups["victim"].Value, k.Groups["zone"].Value, k.Groups["killer"].Value,
                        k.Groups["weapon"].Value, k.Groups["dmg"].Value));
                return;
            case "Channel Disconnected":
                // Each disconnect is logged once per channel (and again as a remote echo), a millisecond apart. Channels
                // to <local> are the front end's loopback, torn down when the client moves from the menu into the
                // universe: not a disconnect.
                if (Disconnect.Match(body) is { Success: true } dc && dc.Groups["remote"].Value == "0"
                    && !body.Contains("remoteAddr=<local>", StringComparison.Ordinal))
                {
                    var (cause, reason) = (dc.Groups["c"].Value, dc.Groups["r"].Value);
                    if (_lastDisconnect is { } last && last.Cause == cause && last.Reason == reason && (ts - last.At).Duration() < TimeSpan.FromSeconds(5))
                        return;
                    _lastDisconnect = (cause, reason, ts);
                    events.Add(new Disconnected(ts, cause, reason));
                }
                return;
            case "SystemQuit":
                if (Quit.Match(body) is { Success: true } qu) events.Add(new GameQuit(ts, qu.Groups["r"].Value.Trim()));
                return;
        }

        if (tag.Length > 0 && body.Contains("nickname=\"", StringComparison.Ordinal) && Nickname.Match(body) is { Success: true } n)
            events.Add(new PlayerLoggedIn(ts, n.Groups["h"].Value));
    }

    private static void HandleUntagged(GameLogLine line, DateTimeOffset ts, List<GameLogEvent> events)
    {
        var body = line.Body;
        if (body.StartsWith("Log started on", StringComparison.Ordinal)) { events.Add(new LogStarted(ts)); return; }
        if (FileVersion.Match(body) is { Success: true } v) { events.Add(new GameVersionDetected(ts, v.Groups["v"].Value)); return; }
        if (body.StartsWith("Executable:", StringComparison.Ordinal) && Channel.Match(body) is { Success: true } c)
        {
            events.Add(new ChannelDetected(ts, c.Groups["c"].Value.ToUpperInvariant()));
            return;
        }
        if (body.StartsWith("[CSessionManager::OnClientSpawned] Spawned!", StringComparison.Ordinal)) { events.Add(new PlayerSpawned(ts)); return; }
        if (TelemetryService.Match(body) is { Success: true } t) events.Add(new TelemetryServiceListening(ts, t.Groups["addr"].Value));
    }

    /// <summary>The HUD echoes every notification on an indented line starting with a quote; those carry nothing new.</summary>
    private static bool IsEcho(GameLogLine line) => line.Text.Length > 0 && char.IsWhiteSpace(line.Text[0]) && line.Body.StartsWith('"');

    private static string? ShipOf(string body) => QtShip.Match(body) is { Success: true } m ? m.Groups["s"].Value : null;

    private static bool IsJunkVehicle(string cls)
    {
        var lower = cls.ToLowerInvariant();
        return lower.Contains("elevator") || lower.Contains("turret") || lower.Contains("tractor") || lower.Contains("chair") || lower.Contains("seat");
    }

    private void EmitNotification(string body, DateTimeOffset ts, List<GameLogEvent> events)
    {
        var m = NotifFull.Match(body);
        var text = m.Success ? m.Groups["text"].Value : body;
        text = Markup.Replace(text, "");
        text = text.Replace("\r", "").Trim();
        if (text.EndsWith(':')) text = text[..^1].TrimEnd();
        text = Regex.Replace(text, @"[ \t]+", " ").Trim();

        var missionId = NotifMission.Match(body) is { Success: true } mid && mid.Groups["id"].Value != "00000000-0000-0000-0000-000000000000"
            ? mid.Groups["id"].Value : null;

        events.Add(Classify(text, ts, missionId));
    }

    internal static GameLogEvent Classify(string text, DateTimeOffset ts, string? missionId)
    {
        if (text.StartsWith("Entering Armistice Zone", StringComparison.Ordinal)) return new ArmisticeChanged(ts, true);
        if (text.StartsWith("Leaving Armistice Zone", StringComparison.Ordinal)) return new ArmisticeChanged(ts, false);
        if (text.StartsWith("Entered Monitored Space", StringComparison.Ordinal)) return new MonitoredSpaceChanged(ts, true);
        if (text.StartsWith("Exited Monitored Space", StringComparison.Ordinal)) return new MonitoredSpaceChanged(ts, false);
        if (text.StartsWith("Entering Private Property", StringComparison.Ordinal)) return new PrivatePropertyChanged(ts, true);
        if (text.StartsWith("Leaving Private Property", StringComparison.Ordinal)) return new PrivatePropertyChanged(ts, false);
        if (Jurisdiction.Match(text) is { Success: true } j) return new JurisdictionEntered(ts, j.Groups["j"].Value.Trim());
        if (Contract.Match(text) is { Success: true } c)
        {
            var change = c.Groups["k"].Value switch
            {
                "Offered" => ContractChange.Offered,
                "Shared" => ContractChange.Shared,
                "Accepted" => ContractChange.Accepted,
                "Complete" or "Completed" => ContractChange.Completed,
                "Failed" => ContractChange.Failed,
                "Abandoned" => ContractChange.Abandoned,
                _ => ContractChange.Withdrawn,
            };
            return new ContractUpdated(ts, change, CleanTitle(c.Groups["t"].Value), missionId);
        }
        if (Objective.Match(text) is { Success: true } o) return new ObjectiveUpdated(ts, o.Groups["t"].Value.Trim(), o.Groups["k"].Value == "Objective Complete");
        if (Crime.Match(text) is { Success: true } cr) return new CrimeCommitted(ts, cr.Groups["c"].Value.Trim());
        if (CrimeStat.Match(text) is { Success: true } cs)
            return new CrimeStatChanged(ts, cs.Groups["d"].Value switch { "Increased" => 1, "Decreased" => -1, _ => 0 });
        if (Injury.Match(text) is { Success: true } inj)
            return new InjuryDetected(ts, inj.Groups["sev"].Value, inj.Groups["part"].Value.Trim(),
                inj.Groups["tier"].Success ? int.Parse(inj.Groups["tier"].Value, CultureInfo.InvariantCulture) : null);
        if (Blueprint.Match(text) is { Success: true } bp) return new BlueprintReceived(ts, CleanTitle(bp.Groups["b"].Value));
        if (Funds.Match(text) is { Success: true } f
            && long.TryParse(f.Groups["amt"].Value.Replace(",", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var amt))
            return new FundsReceived(ts, f.Groups["from"].Value.Trim(), amt);
        if (Party.Match(text) is { Success: true } p) return new PartyMemberChanged(ts, p.Groups["who"].Value, p.Groups["s"].Value == "connected");
        return new HudNotification(ts, text, missionId);
    }

    /// <summary>Drops trailing reward tags like <c>[250 Rep] [BP]</c> from a contract or blueprint title.</summary>
    private static string CleanTitle(string t) => Regex.Replace(t, @"(\s*\[[^\]]*\])+\s*$", "").Trim();
}
