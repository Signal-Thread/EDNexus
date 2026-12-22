using System.Text.Json;
using EDNexus.Core.Holdings;
using SignalThread.Elite.Journal;
using EDNexus.Core.State;

namespace EDNexus.Core.Carrier;

/// <summary>
/// Feature service for running the commander's own fleet carrier: the carrier bank (balance, reserve,
/// available balance, tariffs), its services and crew, who may dock, and any decommission in progress —
/// and from those, the weekly upkeep and how many weeks the balance covers. It reads
/// <c>CarrierStats</c> (the full picture, logged when the carrier management screen opens) and the
/// events that change one part of it in between: <c>CarrierFinance</c>, <c>CarrierBankTransfer</c>,
/// <c>CarrierCrewServices</c>, <c>CarrierDockingPermission</c>, <c>CarrierDecommission</c> and
/// <c>CarrierCancelDecommission</c>. Squadron carriers are ignored (see <see cref="OwnCarrier"/>).
/// </summary>
/// <remarks>
/// Owns its own derived state and never writes <see cref="CommanderState"/>; it only reads the own
/// carrier's id there, which <see cref="StateTracker"/> sets from the same <c>CarrierStats</c> before
/// this tracker sees it (construct it after the <see cref="StateTracker"/>). Carrier finance stays local:
/// nothing here is handed to the Twitch card or Discord.
/// </remarks>
public sealed class CarrierFinanceTracker
{
    private readonly CommanderState _state;
    private readonly object _gate = new();
    private readonly List<CarrierService> _services = new();

    private CarrierFinanceSnapshot? _finance;
    private CarrierDocking? _docking;
    private CarrierDecommissionInfo? _decommission;

    /// <param name="bus">The journal bus to listen on.</param>
    /// <param name="state">Read for the own carrier's id; never written.</param>
    /// <param name="upkeep">Upkeep figures; the embedded table when null.</param>
    public CarrierFinanceTracker(JournalEventBus bus, CommanderState state, CarrierUpkeepTable? upkeep = null)
    {
        _state = state;
        Upkeep = upkeep ?? CarrierUpkeepTable.Default;

        bus.Subscribe("CarrierStats", OnCarrierStats);
        bus.Subscribe("CarrierFinance", OnCarrierFinance);
        bus.Subscribe("CarrierBankTransfer", OnBankTransfer);
        bus.Subscribe("CarrierCrewServices", OnCrewServices);
        bus.Subscribe("CarrierDockingPermission", OnDockingPermission);
        bus.Subscribe("CarrierDecommission", OnDecommission);
        bus.Subscribe("CarrierCancelDecommission", OnCancelDecommission);
        _ = new CommanderSwitch(bus, Reset);
    }

    /// <summary>The upkeep figures the weekly estimate is costed with.</summary>
    public CarrierUpkeepTable Upkeep { get; }

    /// <summary>
    /// Raised after an own-carrier event changed the finances or services, with that event (so a
    /// listener can tell a replayed one from a live one).
    /// </summary>
    public event Action<JournalEntry>? Changed;

    /// <summary>The carrier bank, or null until a <c>CarrierStats</c>/<c>CarrierFinance</c> has been seen.</summary>
    public CarrierFinanceSnapshot? Finance { get { lock (_gate) return _finance; } }

    /// <summary>Who may dock, or null until reported.</summary>
    public CarrierDocking? Docking { get { lock (_gate) return _docking; } }

    /// <summary>The decommission in progress, or null when none is.</summary>
    public CarrierDecommissionInfo? Decommission { get { lock (_gate) return _decommission; } }

    /// <summary>Every service the carrier reported, installed or not, in the order the game listed them.</summary>
    public IReadOnlyList<CarrierService> Services { get { lock (_gate) return _services.ToArray(); } }

    /// <summary>Weekly upkeep for the current services (core fee included, jump maintenance not). Null until services are known.</summary>
    public long? WeeklyUpkeep
    {
        get
        {
            lock (_gate)
                return _services.Count == 0 ? null : Upkeep.WeeklyUpkeep(_services, out _);
        }
    }

    /// <summary>Installed services the upkeep table has no figure for, so the weekly estimate leaves them out.</summary>
    public IReadOnlyList<string> UncostedServices
    {
        get
        {
            lock (_gate)
            {
                Upkeep.WeeklyUpkeep(_services, out var unknown);
                return unknown;
            }
        }
    }

    /// <summary>How many weeks of upkeep the carrier balance covers. Null until both the balance and the services are known.</summary>
    public double? WeeksCovered
    {
        get
        {
            lock (_gate)
            {
                if (_finance is null || _services.Count == 0) return null;
                return CarrierUpkeepTable.WeeksCovered(_finance.CarrierBalance, Upkeep.WeeklyUpkeep(_services, out _));
            }
        }
    }

    private void Reset()
    {
        lock (_gate)
        {
            _finance = null;
            _docking = null;
            _decommission = null;
            _services.Clear();
        }
    }

    private void OnCarrierStats(JournalEntry e)
    {
        // Only the own carrier: StateTracker has already adopted this event's id when it is.
        if (OwnCarrier.IsSquadron(e) || _state.CarrierId is not long mine || e.GetInt64("CarrierID") != mine) return;

        lock (_gate)
        {
            if (e.Raw.TryGetProperty("Finance", out var finance) && finance.ValueKind == JsonValueKind.Object
                && ReadFinance(finance, e.Timestamp) is { } snapshot)
                _finance = snapshot;

            if (e.Raw.TryGetProperty("Crew", out var crew) && crew.ValueKind == JsonValueKind.Array)
            {
                _services.Clear();
                foreach (var member in crew.EnumerateArray())
                    if (ReadCrew(member) is { } service) _services.Add(service);
            }

            if (e.GetString("DockingAccess") is { Length: > 0 } access)
                _docking = new CarrierDocking(access, e.GetBool("AllowNotorious") ?? _docking?.AllowNotorious ?? false);

            // Keep the scrap time a CarrierDecommission gave; CarrierStats only says whether one is pending.
            if (e.GetBool("PendingDecommission") is bool pending)
                _decommission = pending ? _decommission ?? new CarrierDecommissionInfo(null, null) : null;
        }
        Changed?.Invoke(e);
    }

    /// <summary>Tariffs or the reserve changed: the same fields as <c>CarrierStats.Finance</c>, at the top level.</summary>
    private void OnCarrierFinance(JournalEntry e)
    {
        if (!OwnCarrier.Matches(e, _state)) return;
        if (ReadFinance(e.Raw, e.Timestamp) is not { } snapshot) return;
        lock (_gate) _finance = snapshot;
        Changed?.Invoke(e);
    }

    /// <summary>
    /// A deposit or withdrawal: the event gives the new carrier balance only. The reserve is a fixed sum,
    /// so the change lands on the available balance, and the reserve's share is worked out again.
    /// </summary>
    private void OnBankTransfer(JournalEntry e)
    {
        if (!OwnCarrier.Matches(e, _state)) return;
        if (e.GetInt64("CarrierBalance") is not long balance) return;

        lock (_gate)
        {
            if (_finance is { } f)
            {
                var delta = balance - f.CarrierBalance;
                _finance = f with
                {
                    CarrierBalance = balance,
                    AvailableBalance = f.AvailableBalance + delta,
                    ReservePercent = f.ReserveBalance is long reserve && balance > 0
                        ? Math.Round(reserve * 100.0 / balance)
                        : f.ReservePercent,
                    AsOf = e.Timestamp,
                };
            }
            else
            {
                _finance = new CarrierFinanceSnapshot(balance, null, null, null,
                    new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase), e.Timestamp);
            }
        }
        Changed?.Invoke(e);
    }

    /// <summary>Activate, Deactivate, Pause, Resume or Replace one service's crew.</summary>
    private void OnCrewServices(JournalEntry e)
    {
        if (!OwnCarrier.Matches(e, _state)) return;
        if (e.GetString("CrewRole") is not { Length: > 0 } role) return;
        var operation = e.GetString("Operation");
        var crewName = e.GetString("CrewName");

        lock (_gate)
        {
            var index = _services.FindIndex(s => string.Equals(s.Role, role, StringComparison.OrdinalIgnoreCase));
            var current = index >= 0 ? _services[index] : new CarrierService(role, CarrierServiceState.NotInstalled, null);
            var next = Apply(current, operation, crewName);
            if (next is null) return;   // an operation this version does not know: leave the service alone
            if (index >= 0) _services[index] = next;
            else _services.Add(next);
        }
        Changed?.Invoke(e);
    }

    /// <summary>The service after <paramref name="operation"/>, or null for an operation not recognised.</summary>
    internal static CarrierService? Apply(CarrierService service, string? operation, string? crewName)
    {
        var name = string.IsNullOrEmpty(crewName) ? service.CrewName : crewName;
        return operation?.ToLowerInvariant() switch
        {
            "activate" or "resume" => service with { State = CarrierServiceState.Active, CrewName = name },
            "pause" => service with { State = CarrierServiceState.Paused, CrewName = name },
            "deactivate" => service with { State = CarrierServiceState.NotInstalled, CrewName = null },
            "replace" => service with { CrewName = name },
            _ => null,
        };
    }

    private void OnDockingPermission(JournalEntry e)
    {
        if (!OwnCarrier.Matches(e, _state)) return;
        if (e.GetString("DockingAccess") is not { Length: > 0 } access) return;
        lock (_gate) _docking = new CarrierDocking(access, e.GetBool("AllowNotorious") ?? _docking?.AllowNotorious ?? false);
        Changed?.Invoke(e);
    }

    private void OnDecommission(JournalEntry e)
    {
        if (!OwnCarrier.Matches(e, _state)) return;
        DateTimeOffset? scrap = e.GetInt64("ScrapTime") is long unix and > 0 ? DateTimeOffset.FromUnixTimeSeconds(unix) : null;
        lock (_gate) _decommission = new CarrierDecommissionInfo(scrap, e.GetInt64("ScrapRefund"));
        Changed?.Invoke(e);
    }

    private void OnCancelDecommission(JournalEntry e)
    {
        if (!OwnCarrier.Matches(e, _state)) return;
        lock (_gate) _decommission = null;
        Changed?.Invoke(e);
    }

    /// <summary>
    /// Read the bank figures off a <c>Finance</c> object (or a <c>CarrierFinance</c> event, which has the
    /// same fields at the top level). Null when it carries no <c>CarrierBalance</c>.
    /// </summary>
    internal static CarrierFinanceSnapshot? ReadFinance(JsonElement obj, DateTimeOffset asOf)
    {
        if (Long(obj, "CarrierBalance") is not long balance) return null;

        var taxes = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var prop in obj.EnumerateObject())
        {
            const string prefix = "TaxRate_";
            if (prop.Name.Length > prefix.Length && prop.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDouble(out var rate))
                taxes[prop.Name[prefix.Length..]] = rate;
        }

        return new CarrierFinanceSnapshot(
            balance,
            Long(obj, "ReserveBalance"),
            Long(obj, "AvailableBalance"),
            obj.TryGetProperty("ReservePercent", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out var pct) ? pct : null,
            taxes,
            asOf);
    }

    /// <summary>One <c>Crew</c> entry: not installed unless <c>Activated</c>, then running unless <c>Enabled</c> is false.</summary>
    internal static CarrierService? ReadCrew(JsonElement member)
    {
        if (member.ValueKind != JsonValueKind.Object) return null;
        if (!member.TryGetProperty("CrewRole", out var r) || r.ValueKind != JsonValueKind.String || r.GetString() is not { Length: > 0 } role)
            return null;

        var activated = member.TryGetProperty("Activated", out var a) && a.ValueKind == JsonValueKind.True;
        var enabled = !member.TryGetProperty("Enabled", out var en) || en.ValueKind != JsonValueKind.False;
        var state = !activated ? CarrierServiceState.NotInstalled
            : enabled ? CarrierServiceState.Active
            : CarrierServiceState.Paused;
        var name = member.TryGetProperty("CrewName", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        return new CarrierService(role, state, activated ? name : null);
    }

    private static long? Long(JsonElement obj, string prop)
        => obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;
}
