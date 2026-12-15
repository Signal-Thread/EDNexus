namespace StarCitizen.GameLog;

/// <summary>One contract as the log tells it.</summary>
/// <param name="Title">The contract's title from the HUD.</param>
/// <param name="MissionId">The server mission id, when the log gave one.</param>
/// <param name="AcceptedAt">When it was accepted.</param>
public sealed record ScContract(string Title, string? MissionId, DateTimeOffset AcceptedAt)
{
    /// <summary>Objectives announced since it was accepted, in order, with whether each is done.</summary>
    public List<(string Objective, bool Done)> Objectives { get; } = new();
}

/// <summary>
/// The derived state of one Star Citizen play session (one Game.log). Only <see cref="Apply"/> mutates it,
/// mirroring EDNexus's one-writer rule for CommanderState. Fields stay null/empty until the log says
/// something about them: Game.log has no balance, cargo or full location, so neither does this.
/// </summary>
public sealed class StarCitizenSession
{
    private const int RecentLimit = 50;
    private ShopPurchaseRequested? _pendingPurchase;

    /// <summary>Raised after every applied event.</summary>
    public event Action<GameLogEvent>? Changed;

    /// <summary>RSI handle.</summary>
    public string? Handle { get; private set; }
    /// <summary>Client build, e.g. 4.10.193.11644.</summary>
    public string? GameVersion { get; private set; }
    /// <summary>LIVE, PTU, ...</summary>
    public string? Channel { get; private set; }
    /// <summary>Server shard id.</summary>
    public string? Shard { get; private set; }
    /// <summary>When this log started (first timestamp seen).</summary>
    public DateTimeOffset? StartedAt { get; private set; }
    /// <summary>Timestamp of the last event applied.</summary>
    public DateTimeOffset? LastEventAt { get; private set; }
    /// <summary>Where the game said its telemetry service listens (e.g. 127.0.0.1:2942), or null.</summary>
    public string? TelemetryAddress { get; private set; }
    /// <summary>True between entering the universe and disconnecting/quitting.</summary>
    public bool InUniverse { get; private set; }

    /// <summary>Last location code with a local inventory (station, outpost, city).</summary>
    public string? Location { get; private set; }
    /// <summary>Last jurisdiction entered.</summary>
    public string? Jurisdiction { get; private set; }
    /// <summary>Inside an armistice zone; null until the log says either way.</summary>
    public bool? InArmistice { get; private set; }
    /// <summary>Inside monitored space; null until known.</summary>
    public bool? InMonitoredSpace { get; private set; }
    /// <summary>On private property; null until known.</summary>
    public bool? OnPrivateProperty { get; private set; }
    /// <summary>Ship class the player is piloting, or null on foot / unknown.</summary>
    public string? CurrentShip { get; private set; }
    /// <summary>Last ship class seen in any ship line (survives leaving the seat).</summary>
    public string? LastShip { get; private set; }
    /// <summary>Selected quantum destination while a jump is pending/under way.</summary>
    public string? QuantumDestination { get; private set; }
    /// <summary>Quantum jumps completed this session.</summary>
    public int QuantumJumps { get; private set; }

    /// <summary>Contracts accepted and not yet ended, by title.</summary>
    public Dictionary<string, ScContract> ActiveContracts { get; } = new(StringComparer.Ordinal);
    /// <summary>Contracts completed this session.</summary>
    public int ContractsCompleted { get; private set; }
    /// <summary>Contracts failed or abandoned this session.</summary>
    public int ContractsFailed { get; private set; }
    /// <summary>Blueprints received this session.</summary>
    public List<string> Blueprints { get; } = new();

    /// <summary>aUEC received from other players this session.</summary>
    public long FundsReceived { get; private set; }
    /// <summary>aUEC spent at shop kiosks this session (successful purchases only).</summary>
    public decimal ShopSpend { get; private set; }
    /// <summary>Successful purchases: item code, quantity, price.</summary>
    public List<(string Item, int Quantity, decimal Price)> Purchases { get; } = new();

    /// <summary>Crimes committed this session.</summary>
    public List<string> Crimes { get; } = new();
    /// <summary>Net CrimeStat changes seen (+ increases, - decreases; reset on "cleared").</summary>
    public int CrimeStatDelta { get; private set; }
    /// <summary>Untreated injuries: body part → severity/tier text. Cleared by a med bed.</summary>
    public Dictionary<string, string> Injuries { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Deaths this session.</summary>
    public int Deaths { get; private set; }
    /// <summary>Kills by the player (only logged by 4.0.2-4.3 clients).</summary>
    public int Kills { get; private set; }

    /// <summary>Party members currently connected.</summary>
    public HashSet<string> Party { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>When each member in <see cref="Party"/> was last seen connecting.</summary>
    public Dictionary<string, DateTimeOffset> PartyJoinedAt { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Party members who disconnected this session and have not come back, with when they left.</summary>
    public Dictionary<string, DateTimeOffset> PartyLeftAt { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Last <c>50</c> events, newest last.</summary>
    public IReadOnlyList<GameLogEvent> Recent => _recent;
    private readonly List<GameLogEvent> _recent = new();

    /// <summary>Applies one event. Unknown event types only update <see cref="Recent"/>.</summary>
    public void Apply(GameLogEvent e)
    {
        StartedAt ??= e.Timestamp == DateTimeOffset.MinValue ? null : e.Timestamp;
        LastEventAt = e.Timestamp;

        switch (e)
        {
            case LogStarted:
                ResetForNewLog(e.Timestamp);
                break;
            case GameVersionDetected v: GameVersion = v.Version; break;
            case ChannelDetected c: Channel = c.Channel; break;
            case PlayerLoggedIn l: Handle = l.Handle; break;
            case JoinedShard s: Shard = s.Shard; break;
            case TelemetryServiceListening tl: TelemetryAddress = tl.Address; break;
            case EnteredUniverse: InUniverse = true; break;
            case Disconnected or GameQuit:
                InUniverse = false;
                CurrentShip = null;
                QuantumDestination = null;
                break;

            case LocationChanged loc: Location = loc.Location; break;
            case JurisdictionEntered j: Jurisdiction = j.Jurisdiction; break;
            case ArmisticeChanged a: InArmistice = a.Inside; break;
            case MonitoredSpaceChanged m: InMonitoredSpace = m.Inside; break;
            case PrivatePropertyChanged p: OnPrivateProperty = p.Inside; break;
            case ShipControlChanged sc:
                LastShip = sc.Ship;
                CurrentShip = sc.Boarded ? sc.Ship : (CurrentShip == sc.Ship ? null : CurrentShip);
                break;
            case QuantumTargetSelected q:
                QuantumDestination = q.Destination;
                if (q.Ship is not null) LastShip = q.Ship;
                break;
            case QuantumArrived qa:
                QuantumJumps++;
                if (QuantumDestination is not null) Location = QuantumDestination;
                QuantumDestination = null;
                if (qa.Ship is not null) LastShip = qa.Ship;
                break;

            case ContractUpdated cu: ApplyContract(cu); break;
            case ObjectiveUpdated o: ApplyObjective(o); break;
            case MissionEnded me:
                // The HUD "Contract Complete" already counted it; this only closes a contract the HUD missed.
                var match = ActiveContracts.FirstOrDefault(kv => kv.Value.MissionId == me.MissionId);
                if (match.Key is not null)
                {
                    ActiveContracts.Remove(match.Key);
                    if (me.CompletionType.Equals("Complete", StringComparison.OrdinalIgnoreCase)) ContractsCompleted++;
                    else ContractsFailed++;
                }
                break;
            case BlueprintReceived b: Blueprints.Add(b.Blueprint); break;

            case FundsReceived f: FundsReceived += f.Amount; break;
            case ShopPurchaseRequested pr: _pendingPurchase = pr; break;
            case ShopResult r:
                if (r.Success && _pendingPurchase is { } pending && pending.Shop == r.Shop
                    && r.Kind.Equals("Buying", StringComparison.OrdinalIgnoreCase))
                {
                    Purchases.Add((pending.Item, pending.Quantity, pending.Price));
                    ShopSpend += pending.Price;
                }
                _pendingPurchase = null;
                break;

            case CrimeCommitted cr: Crimes.Add(cr.Crime); break;
            case CrimeStatChanged cs: CrimeStatDelta = cs.Direction == 0 ? 0 : CrimeStatDelta + cs.Direction; break;
            case InjuryDetected inj:
                Injuries[inj.BodyPart] = inj.Tier is { } t ? $"{inj.Severity} (tier {t})" : inj.Severity;
                break;
            case MedBedHealed: Injuries.Clear(); break;
            case PlayerDied d:
                if (Handle is null || string.Equals(d.Actor, Handle, StringComparison.OrdinalIgnoreCase))
                {
                    Deaths++;
                    CurrentShip = null;
                    QuantumDestination = null;
                }
                break;
            case ActorKilled k:
                if (Handle is not null && string.Equals(k.Killer, Handle, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(k.Victim, Handle, StringComparison.OrdinalIgnoreCase)) Kills++;
                else if (Handle is not null && string.Equals(k.Victim, Handle, StringComparison.OrdinalIgnoreCase)) Deaths++;
                break;

            case PartyMemberChanged pm:
                if (pm.Connected)
                {
                    Party.Add(pm.Member);
                    PartyJoinedAt[pm.Member] = pm.Timestamp;
                    PartyLeftAt.Remove(pm.Member);
                }
                else
                {
                    Party.Remove(pm.Member);
                    PartyJoinedAt.Remove(pm.Member);
                    PartyLeftAt[pm.Member] = pm.Timestamp;
                }
                break;
        }

        _recent.Add(e);
        if (_recent.Count > RecentLimit) _recent.RemoveAt(0);
        Changed?.Invoke(e);
    }

    private void ApplyContract(ContractUpdated cu)
    {
        switch (cu.Change)
        {
            case ContractChange.Accepted:
                ActiveContracts[cu.Title] = new ScContract(cu.Title, cu.MissionId, cu.Timestamp);
                break;
            case ContractChange.Completed:
                if (!ActiveContracts.Remove(cu.Title) && cu.MissionId is not null) RemoveById(cu.MissionId);
                ContractsCompleted++;
                break;
            case ContractChange.Failed:
            case ContractChange.Abandoned:
            case ContractChange.Withdrawn:
                if (!ActiveContracts.Remove(cu.Title) && cu.MissionId is not null) RemoveById(cu.MissionId);
                ContractsFailed++;
                break;
        }
    }

    private bool RemoveById(string missionId)
    {
        var key = ActiveContracts.FirstOrDefault(kv => kv.Value.MissionId == missionId).Key;
        return key is not null && ActiveContracts.Remove(key);
    }

    private void ApplyObjective(ObjectiveUpdated o)
    {
        // Objective notifications carry no mission id; attach to the most recently accepted contract.
        var contract = ActiveContracts.Values.OrderByDescending(c => c.AcceptedAt).FirstOrDefault();
        if (contract is null) return;
        var i = contract.Objectives.FindIndex(x => x.Objective == o.Objective);
        if (i >= 0) contract.Objectives[i] = (o.Objective, o.Completed || contract.Objectives[i].Done);
        else contract.Objectives.Add((o.Objective, o.Completed));
    }

    private void ResetForNewLog(DateTimeOffset ts)
    {
        StartedAt = ts;
        InUniverse = false;
        TelemetryAddress = null;
        Shard = null; Location = null; Jurisdiction = null;
        InArmistice = null; InMonitoredSpace = null; OnPrivateProperty = null;
        CurrentShip = null; QuantumDestination = null; QuantumJumps = 0;
        ActiveContracts.Clear(); ContractsCompleted = 0; ContractsFailed = 0; Blueprints.Clear();
        FundsReceived = 0; ShopSpend = 0; Purchases.Clear(); _pendingPurchase = null;
        Crimes.Clear(); CrimeStatDelta = 0; Injuries.Clear(); Deaths = 0; Kills = 0;
        Party.Clear(); PartyJoinedAt.Clear(); PartyLeftAt.Clear(); _recent.Clear();
    }
}
