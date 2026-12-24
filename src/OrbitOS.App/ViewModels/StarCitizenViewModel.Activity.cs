using System.Collections.ObjectModel;
using OrbitOS.App.Resources;
using OrbitOS.App.Services;
using SignalThread.Orbit.Telemetry;
using Nexus.UI.Dashboard;

namespace OrbitOS.App.ViewModels;

// Operator modes (#379): what the player is doing, from the telemetry's operator mode, crew role and locomotion.
// It drives the activity tabs (Flight, On foot, Combat, Mining, Salvage, and a Scanning tab the commander makes)
// and tags time and balance changes by activity on the Earnings card.
public sealed partial class StarCitizenViewModel
{
    /// <summary>Activity ids, as <see cref="ActivityOf"/> returns them and <c>TabFollowOff</c> stores them.</summary>
    internal const string ShipActivity = "ship", FootActivity = "foot", CombatActivity = "combat", MiningActivity = "mining",
        SalvageActivity = "salvage", ScanActivity = "scan";

    /// <summary>Default activity tab ids. Stable: they are persisted. Scanning has no default tab.</summary>
    internal const string MiningTab = "sc-mining", SalvageTab = "sc-salvage", CombatTab = "sc-combat", ScanTab = "sc-scan";

    private string? _followCandidate;
    private DateTimeOffset _followSince;
    private string? _followedActivity;
    private readonly ScActivityLedger _activityLedger = new();
    private string _activityEarningsKey = "";

    /// <summary>The clock for countdowns and the tab-follow delay; replaced in tests.</summary>
    internal Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

    /// <summary>Time and aUEC per activity this session ("Mining  42 min  +120,000"), most time first.</summary>
    public ObservableCollection<string> ActivityEarningsLines { get; } = new();

    /// <summary>
    /// What the player is doing, as an activity id: "foot" on foot or in EVA; seated, the operator mode decides
    /// (mining, salvage, scan, combat for gunnery, turret and missiles), a gunner's seat is combat, anything else
    /// in a vehicle is "ship". Null when the snapshot says nothing.
    /// </summary>
    internal static string? ActivityOf(ScTelemetrySnapshot? snap)
    {
        if (snap is not { Frames: > 0 }) return null;
        var a = snap.Actor;
        if (a?.LocomotionState is ScLocomotion.OnFoot or ScLocomotion.Eva) return FootActivity;
        var mode = a?.OperatorMode switch
        {
            ScOperatorMode.Mining => MiningActivity,
            ScOperatorMode.Salvage => SalvageActivity,
            ScOperatorMode.Scanning => ScanActivity,
            ScOperatorMode.Combat or ScOperatorMode.Turret or ScOperatorMode.Missile => CombatActivity,
            _ => null,
        };
        if (mode is not null) return mode;
        if (a?.Role == ScCrewRole.Gunner || snap.Turret is not null) return CombatActivity;
        if (snap.Vehicle is not null || a?.LocomotionState == ScLocomotion.Seated) return ShipActivity;
        return a is not null ? FootActivity : null;
    }

    /// <summary>
    /// Tells the dashboard what the player is doing (an activity id, or null when unknown). While an activity tab
    /// is shown, a change of activity switches to that activity's tab: after
    /// <c>TabFollowDelaySeconds</c>, unless the activity is in <c>TabFollowOff</c>. A tab picked by hand stays until
    /// the activity changes, and an automatic switch is not remembered as the startup tab.
    /// </summary>
    public void FollowActivity(string? activity) => FollowActivity(activity, Clock());

    /// <inheritdoc cref="FollowActivity(string?)"/>
    internal void FollowActivity(string? activity, DateTimeOffset now)
    {
        if (activity is null) return;
        if (activity != _followCandidate)
        {
            _followCandidate = activity;
            _followSince = now;
        }
        var settings = _settings();
        if (now - _followSince < TimeSpan.FromSeconds(Math.Max(0, settings.TabFollowDelaySeconds))) return;
        if (activity == _followedActivity) return; // no change: leave a hand-picked tab alone
        _followedActivity = activity;
        if (settings.TabFollowOff.Contains(activity, StringComparer.Ordinal)) return;

        var active = WorkspaceTabs.ActiveId;
        if (!IsActivityTab(active)) return;
        if (TabFor(activity) is { } target && !string.Equals(target, active, StringComparison.OrdinalIgnoreCase))
            WorkspaceTabs.Select(target, remember: false);
    }

    private static readonly (string Activity, string TabId, Func<string> Name)[] ActivityTabs =
    [
        (ShipActivity, FlightTab, () => StarCitizenStrings.TabFlight),
        (FootActivity, FootTab, () => StarCitizenStrings.TabFoot),
        (CombatActivity, CombatTab, () => StarCitizenStrings.TabCombat),
        (MiningActivity, MiningTab, () => StarCitizenStrings.TabMining),
        (SalvageActivity, SalvageTab, () => StarCitizenStrings.TabSalvage),
        (ScanActivity, ScanTab, () => StarCitizenStrings.TabScan),
    ];

    /// <summary>
    /// The tab for an activity: its default tab when it exists, else a tab named like it (so a tab the commander
    /// names "Combat" gets combat), else, for the seated activities, the Flight tab.
    /// </summary>
    private string? TabFor(string activity)
    {
        var entry = ActivityTabs.FirstOrDefault(a => a.Activity == activity);
        if (entry.TabId is null) return null;
        if (WorkspaceTabs.Exists(entry.TabId)) return entry.TabId;
        var name = entry.Name();
        if (WorkspaceTabs.Tabs.FirstOrDefault(t => string.Equals(t.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)) is { } named)
            return named.Id;
        return activity != FootActivity && WorkspaceTabs.Exists(FlightTab) ? FlightTab : null;
    }

    private bool IsActivityTab(string id)
        => ActivityTabs.Any(a => TabFor(a.Activity) is { } tab && string.Equals(tab, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Per refresh: feed the activity ledger and show its lines.</summary>
    private void ShowActivityEarnings(ScTelemetrySnapshot? snap, bool live)
    {
        if (live && snap is { IsStale: false })
            _activityLedger.Observe(ActivityOf(snap), snap.Actor?.KnownBalance, snap.ReceivedAt);
        var lines = _activityLedger.Totals
            .Where(kv => kv.Value.Time >= TimeSpan.FromMinutes(1) || kv.Value.Net != 0)
            .OrderByDescending(kv => kv.Value.Time)
            .Select(kv => $"{ActivityName(kv.Key)}  {Elapsed(kv.Value.Time)}" + (kv.Value.Net != 0 ? $"  {Signed(kv.Value.Net)}" : ""))
            .ToList();
        SyncLines(ActivityEarningsLines, lines, ref _activityEarningsKey);
        MiningTime = TimeSpent(MiningActivity);
        SalvageTime = TimeSpent(SalvageActivity);
    }

    private void ResetActivity()
    {
        _activityLedger.Reset();
        _followCandidate = null;
        _followedActivity = null;
        _refineryDone.Clear();
        SyncLines(RefineryLines, _refineryDone, ref _refineryKey);
    }

    /// <summary>Display name of an activity id.</summary>
    internal static string ActivityName(string activity) => activity switch
    {
        ShipActivity => "Flight",
        FootActivity => "On foot",
        CombatActivity => "Combat",
        MiningActivity => "Mining",
        SalvageActivity => "Salvage",
        ScanActivity => "Scanning",
        _ => activity,
    };
}
