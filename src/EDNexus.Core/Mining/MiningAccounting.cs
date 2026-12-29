using System.Globalization;
using EDNexus.Core.Market;
using EDNexus.Core.Settings;
using EDNexus.Core.State;

namespace EDNexus.Core.Mining;

/// <summary>One commander's mined totals as of some day.</summary>
/// <param name="TodayValue">Credits refined today; units whose price wasn't known don't add to it.</param>
/// <param name="TodayUnits">Tonnes refined today.</param>
/// <param name="LastDate">The last earlier day with mining ("yyyy-MM-dd"), or null.</param>
public sealed record MiningDay(long TodayValue, int TodayUnits, string? LastDate, long LastValue, int LastUnits)
{
    public static readonly MiningDay Empty = new(0, 0, null, 0, 0);
}

/// <summary>What the mining card reads: the kept figures, never the means to change them. UI thread only.</summary>
public interface IMiningLedger
{
    /// <summary>The credit value from which a commodity counts as worth mining; 0 when unset.</summary>
    int MinValueThreshold { get; }

    /// <summary>Learned galactic-average price per commodity symbol.</summary>
    IReadOnlyDictionary<string, int> KnownPrices { get; }

    /// <summary>The current commander's totals as they stand at <paramref name="now"/>.</summary>
    MiningDay DayAt(DateTimeOffset now);
}

/// <summary>
/// Keeps what mining leaves behind in the settings: refined units toward the commander's daily total,
/// planetary spots worth returning to, and the average prices seen in markets. It follows the engine's
/// events directly, so it does not matter whether a card is shown, cleared or rebuilt.
/// </summary>
/// <remarks>
/// It outlives the engine hosts it is attached to. Whose unit it is, and whether it is real (not developer
/// mode's), is settled when the event arrives, on the engine's thread. The settings are only touched on the
/// UI thread, where the rest of the app edits and writes them: right away in memory, and on disk at most
/// <see cref="SaveDelay"/> later, so a run of units is one write. Call <see cref="Flush"/> before the app ends.
/// Totals belong to one commander; prices and spots are facts about the galaxy and are shared.
/// </remarks>
public sealed class MiningAccounting : IMiningLedger
{
    /// <summary>The longest a change waits to be written.</summary>
    internal static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(2);

    private readonly MiningSettings _settings;
    private readonly Action _save;
    private readonly Action<Action> _post;
    private readonly Func<bool> _isSuppressed;
    private readonly ITimer _saveTimer;

    private readonly object _gate = new();
    private List<Action> _pending = [];          // under _gate; empty again as soon as the UI thread gets to it
    private CommanderState? _state;              // the attached engine's
    private bool _unsaved;                       // UI thread

    /// <param name="save">Writes the settings. Called on the UI thread.</param>
    /// <param name="post">Runs something on the UI thread later.</param>
    /// <param name="isSuppressed">True while the events are developer mode's inventions.</param>
    public MiningAccounting(
        MiningSettings settings, Action save, Action<Action> post, Func<bool>? isSuppressed = null, TimeProvider? time = null)
    {
        _settings = settings;
        _save = save;
        _post = post;
        _isSuppressed = isSuppressed ?? (static () => false);
        _saveTimer = (time ?? TimeProvider.System).CreateTimer(
            _ => _post(Save), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Follows an engine, from before it starts publishing. A later call moves on to that one.</summary>
    public void Attach(MiningTracker mining, MarketTracker market, CommanderState state)
    {
        Volatile.Write(ref _state, state);
        mining.UnitRefined += unit =>
        {
            var commander = state.Epoch;
            Enqueue(() => Record(unit, commander));
        };
        // Also from the replay at startup: a price is the same whenever it was seen.
        market.Changed += () =>
        {
            if (market.Current is { } board) Enqueue(() => Learn(board));
        };
    }

    private void Enqueue(Action change)
    {
        if (_isSuppressed()) return;
        lock (_gate)
        {
            _pending.Add(change);
            if (_pending.Count > 1) return;   // already on its way
        }
        _post(Apply);
    }

    /// <summary>Applies everything that has arrived and writes it now. UI thread; for when the app closes.</summary>
    public void Flush()
    {
        Apply();
        Save();
    }

    private void Apply()
    {
        List<Action> changes;
        lock (_gate)
        {
            changes = _pending;
            _pending = [];
        }
        foreach (var change in changes) change();
    }

    private void MarkUnsaved()
    {
        if (_unsaved) return;
        _unsaved = true;
        _saveTimer.Change(SaveDelay, Timeout.InfiniteTimeSpan);
    }

    private void Save()
    {
        if (!_unsaved) return;
        _unsaved = false;
        _save();
    }

    private void Record(RefinedUnit unit, CommanderEpoch commander)
    {
        SwitchTotalsTo(commander);
        RollOver(_settings, Date(unit.Timestamp));

        var credits = _settings.KnownPrices.GetValueOrDefault(unit.Symbol);
        _settings.SessionUnits += 1;
        _settings.SessionValue += Math.Max(0, credits);

        // Refined in an SRV and worth mining: a planetary spot worth coming back to. The list is swapped
        // rather than edited, since the engine reads it from the journal thread on arrival.
        if (unit.Position is not null && _settings.MinValueThreshold > 0 && credits >= _settings.MinValueThreshold)
            _settings.KnownSpots = MiningSpotBook.Record(_settings.KnownSpots, unit, credits);
        MarkUnsaved();
    }

    private void Learn(MarketSnapshot board)
    {
        foreach (var c in board.Commodities)
        {
            if (c.MeanPrice <= 0 || (_settings.KnownPrices.TryGetValue(c.Symbol, out var known) && known == c.MeanPrice)) continue;
            _settings.KnownPrices[c.Symbol] = c.MeanPrice;
            MarkUnsaved();
        }
    }

    int IMiningLedger.MinValueThreshold => _settings.MinValueThreshold;

    IReadOnlyDictionary<string, int> IMiningLedger.KnownPrices => _settings.KnownPrices;

    /// <inheritdoc/>
    public MiningDay DayAt(DateTimeOffset now)
    {
        var commander = Volatile.Read(ref _state)?.Epoch ?? CommanderEpoch.Unidentified;
        if (TotalsOf(commander) is not { } totals) return MiningDay.Empty;

        var copy = new MiningTotals();
        copy.CopyFrom(totals);
        RollOver(copy, Date(now));
        return new MiningDay(copy.SessionValue, copy.SessionUnits, copy.LastSessionDate, copy.LastSessionValue, copy.LastSessionUnits);
    }

    /// <summary>
    /// The totals kept for a commander, or null. Totals from before they had an owner belong to whoever
    /// is asked about first.
    /// </summary>
    private MiningTotals? TotalsOf(CommanderEpoch commander)
        => commander.IsSameCommander(_settings.TotalsFrontierId, _settings.TotalsCommander)
            ? _settings
            : _settings.OtherCommanders.Find(t => commander.Matches(t.TotalsFrontierId, t.TotalsCommander) == true);

    /// <summary>Puts the commander's totals in the settings' own fields, and sets the previous one's aside.</summary>
    private void SwitchTotalsTo(CommanderEpoch commander)
    {
        var found = TotalsOf(commander);
        if (!ReferenceEquals(found, _settings))
        {
            var previous = new MiningTotals();
            previous.CopyFrom(_settings);
            if (found is not null) _settings.OtherCommanders.Remove(found);
            _settings.OtherCommanders.Add(previous);
            _settings.CopyFrom(found ?? new MiningTotals());
        }
        _settings.TotalsFrontierId = commander.FrontierId ?? _settings.TotalsFrontierId;
        _settings.TotalsCommander = commander.Name ?? _settings.TotalsCommander;
    }

    /// <summary>Starts <paramref name="today"/>, keeping the day before it as the last one if anything was mined.</summary>
    private static void RollOver(MiningTotals totals, string today)
    {
        if (totals.SessionDate == today) return;
        if (totals.SessionDate is not null && totals.SessionUnits > 0)
        {
            totals.LastSessionDate = totals.SessionDate;
            totals.LastSessionValue = totals.SessionValue;
            totals.LastSessionUnits = totals.SessionUnits;
        }
        totals.SessionDate = today;
        totals.SessionValue = 0;
        totals.SessionUnits = 0;
    }

    private static string Date(DateTimeOffset when) => when.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
