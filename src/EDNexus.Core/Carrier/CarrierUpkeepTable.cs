using System.Text.Json;

namespace EDNexus.Core.Carrier;

/// <summary>
/// What running a fleet carrier costs and how its jump countdown is phased — figures the journal never
/// reports. Loaded from the embedded <c>Carrier/Data/fleet-carrier.json</c>, whose every value is cited in
/// <c>Carrier/Data/SOURCES.md</c>. Frontier changes these, so they live in data, not code.
/// </summary>
public sealed class CarrierUpkeepTable
{
    private static readonly Lazy<CarrierUpkeepTable> Lazy = new(Load);

    /// <summary>The embedded table.</summary>
    public static CarrierUpkeepTable Default => Lazy.Value;

    private readonly Dictionary<string, ServiceCost> _services;

    /// <summary>Build a table from explicit figures (tests, or a future user override).</summary>
    /// <param name="coreWeekly">The weekly fee that covers the core services.</param>
    /// <param name="perJump">Maintenance charged for each jump, with the weekly upkeep.</param>
    /// <param name="lockdownLead">How long before departure the jump locks in.</param>
    /// <param name="services">Optional service role → weekly cost while active and while suspended.</param>
    /// <param name="coreRoles">Roles paid for by <paramref name="coreWeekly"/>.</param>
    public CarrierUpkeepTable(
        long coreWeekly,
        long perJump,
        TimeSpan lockdownLead,
        IReadOnlyDictionary<string, (long Active, long Paused)> services,
        IEnumerable<string>? coreRoles = null)
    {
        CoreWeekly = coreWeekly;
        PerJumpMaintenance = perJump;
        JumpLockdownLead = lockdownLead;
        _services = new Dictionary<string, ServiceCost>(StringComparer.OrdinalIgnoreCase);
        foreach (var (role, cost) in services) _services[role] = new ServiceCost(false, cost.Active, cost.Paused);
        foreach (var role in coreRoles ?? Array.Empty<string>()) _services[role] = new ServiceCost(true, 0, 0);
    }

    /// <summary>The weekly fee that keeps the carrier and its core services (bridge crew, market, tritium depot) running.</summary>
    public long CoreWeekly { get; }

    /// <summary>Maintenance charged for each jump, deducted with the weekly upkeep.</summary>
    public long PerJumpMaintenance { get; }

    /// <summary>How long before departure a booked jump locks in (pads retract, it can no longer be stopped).</summary>
    public TimeSpan JumpLockdownLead { get; }

    /// <summary>Whether <paramref name="role"/> is a core service, paid for by <see cref="CoreWeekly"/>.</summary>
    public bool IsCore(string role) => _services.TryGetValue(role, out var c) && c.Core;

    /// <summary>
    /// What one service adds to the weekly upkeep in its current state: nothing when not installed or core,
    /// the suspended retainer when paused, the full cost when active. Null when the role is not in the table
    /// (a service added after the data file was last updated), so the caller can say the total is partial.
    /// </summary>
    public long? WeeklyCost(CarrierService service)
    {
        if (service.State == CarrierServiceState.NotInstalled) return 0;
        if (!_services.TryGetValue(service.Role, out var cost)) return null;
        if (cost.Core) return 0;
        return service.State == CarrierServiceState.Active ? cost.Active : cost.Paused;
    }

    /// <summary>
    /// Weekly upkeep for this set of services: the core fee plus each installed service's cost. Jump
    /// maintenance is not included; it depends on how often the carrier moves.
    /// </summary>
    /// <param name="services">The carrier's services.</param>
    /// <param name="unknownRoles">Installed roles the table has no cost for (counted as zero).</param>
    public long WeeklyUpkeep(IEnumerable<CarrierService> services, out IReadOnlyList<string> unknownRoles)
    {
        var total = CoreWeekly;
        var unknown = new List<string>();
        foreach (var service in services)
        {
            if (WeeklyCost(service) is { } cost) total += cost;
            else unknown.Add(service.Role);
        }
        unknownRoles = unknown;
        return total;
    }

    /// <summary>
    /// How many whole-or-part weeks of upkeep <paramref name="balance"/> pays for at
    /// <paramref name="weeklyUpkeep"/>. Null when the upkeep is not positive (nothing to divide by).
    /// A negative balance (a carrier in debt) gives zero.
    /// </summary>
    public static double? WeeksCovered(long balance, long weeklyUpkeep)
        => weeklyUpkeep <= 0 ? null : Math.Max(0, balance) / (double)weeklyUpkeep;

    private sealed record ServiceCost(bool Core, long Active, long Paused);

    private static CarrierUpkeepTable Load()
    {
        var asm = typeof(CarrierUpkeepTable).Assembly;
        var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(".fleet-carrier.json", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Embedded carrier resource 'fleet-carrier.json' not found.");
        using var stream = asm.GetManifestResourceStream(name)!;
        var dto = JsonSerializer.Deserialize<Dto>(stream, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
        }) ?? throw new InvalidOperationException("Carrier resource 'fleet-carrier.json' deserialized to null.");

        var services = new Dictionary<string, (long, long)>(StringComparer.OrdinalIgnoreCase);
        var core = new List<string>();
        foreach (var (role, s) in dto.Services ?? new())
        {
            if (s.Core) core.Add(role);
            else services[role] = (s.Active, s.Paused);
        }
        return new CarrierUpkeepTable(dto.CoreWeeklyUpkeep, dto.PerJumpMaintenance,
            TimeSpan.FromSeconds(dto.JumpLockdownLeadSeconds), services, core);
    }

    private sealed record Dto(long CoreWeeklyUpkeep, long PerJumpMaintenance, int JumpLockdownLeadSeconds, Dictionary<string, ServiceDto>? Services);
    private sealed record ServiceDto(bool Core, long Active, long Paused);
}
