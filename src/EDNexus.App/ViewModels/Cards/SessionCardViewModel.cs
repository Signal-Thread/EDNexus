using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDNexus.Core.Session;
using EDNexus.Core.State;

namespace EDNexus.App.ViewModels;

/// <summary>
/// The play session's money: net, credits per active hour, a breakdown by activity with each one's own
/// rate, the top activity and the biggest single payout. When the commander quits (or a new session
/// starts after a gap) the finished session's summary is pinned on the card until dismissed, and either
/// can be copied as plain text for Discord or Reddit.
/// </summary>
/// <remarks>
/// Pulls a snapshot from <see cref="SessionLedger"/> on the UI tick, like every card; it never writes
/// engine state. Every string comes from <see cref="SessionStrings"/> and every figure is formatted in the
/// current culture by <see cref="SessionFormat"/>.
/// </remarks>
public sealed partial class SessionCardViewModel : CardViewModel
{
    private string _signature = "";
    private SessionSummary? _seenSummary;
    private LedgerSnapshot? _pinned;
    private LedgerSnapshot _latest = LedgerSnapshot.Empty;

    public SessionCardViewModel(DashboardContext context) : base(context, "session", SessionStrings.CardTitle, 452) { }

    [ObservableProperty] private string _status = SessionStrings.Get("NoSession");
    [ObservableProperty] private bool _hasSession;
    [ObservableProperty] private string _net = "—";
    [ObservableProperty] private string _perHour = "—";
    [ObservableProperty] private string _earned = "—";
    [ObservableProperty] private string _spent = "—";
    [ObservableProperty] private string _invested = "—";
    [ObservableProperty] private string _duration = "—";
    [ObservableProperty] private string _activeTime = "—";
    [ObservableProperty] private string _topActivity = "—";
    [ObservableProperty] private string _biggestPayout = "—";
    [ObservableProperty] private bool _hasInvestment;
    [ObservableProperty] private bool _isNegative;

    /// <summary>True while a finished session's summary is pinned on the card.</summary>
    [ObservableProperty] private bool _hasSummary;

    /// <summary>The pinned summary, as the text that would be copied.</summary>
    [ObservableProperty] private string _summaryText = "";

    /// <summary>Feedback after a copy ("Copied").</summary>
    [ObservableProperty] private string _copyStatus = "";

    /// <summary>One row per category with lines: earnings first, then outgoings.</summary>
    public ObservableCollection<SessionCategoryRow> Rows { get; } = new();

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => HasSession ? JoinSummary(Net, PerHour, Duration) : Status;

    public override void Update(CommanderState state)
    {
        var ledger = Context.Host.Ledger;

        // A session that ended live (Shutdown, or a gap before a new LoadGame) pins its summary. A replayed
        // end is history the commander has already seen.
        if (ledger.LastSummary is { } summary && !ReferenceEquals(summary, _seenSummary))
        {
            _seenSummary = summary;
            if (summary.IsLive && summary.Ledger.HasLines)
            {
                _pinned = summary.Ledger;
                SummaryText = SessionFormat.SummaryText(summary.Ledger);
                HasSummary = true;
                CopyStatus = "";
            }
        }

        var snapshot = ledger.Snapshot;
        _latest = snapshot;

        // The dashboard ticks four times a second; rebuild only when something moved.
        var session = snapshot.Session;
        var signature = string.Join("|",
            session?.Number, session?.HasEnded, snapshot.InProgress, snapshot.Lines.Count,
            (long)snapshot.ActiveTime.TotalMinutes, (long)(session?.Duration.TotalMinutes ?? 0),
            CultureInfo.CurrentCulture.Name);
        if (signature == _signature) return;
        _signature = signature;

        HasSession = session is not null;
        Status = StatusLine(snapshot);
        Net = SessionFormat.Credits(snapshot.Net);
        IsNegative = snapshot.Net < 0;
        PerHour = SessionFormat.PerHour(snapshot.NetPerHour, signed: true) ?? SessionStrings.Get("NoRateYet");
        Earned = SessionFormat.Credits(snapshot.Earned);
        Spent = SessionFormat.Credits(snapshot.Spent);
        Invested = SessionFormat.Credits(snapshot.Invested);
        HasInvestment = snapshot.Invested != 0;
        Duration = SessionFormat.Duration(session?.Duration ?? TimeSpan.Zero);
        ActiveTime = SessionFormat.Duration(snapshot.ActiveTime);
        TopActivity = snapshot.TopActivity is { } top
            ? SessionStrings.Format("CategoryRateFormat", top.Category.DisplayName(), SessionFormat.Credits(top.Total))
            : SessionStrings.Get("NothingYet");
        BiggestPayout = snapshot.BiggestPayout is { } big
            ? SessionStrings.Format("CategoryRateFormat", SessionFormat.Credits(big.Amount), big.Detail ?? big.Category.DisplayName())
            : SessionStrings.Get("NothingYet");

        Rows.Clear();
        foreach (var c in snapshot.Categories)
            Rows.Add(new SessionCategoryRow(c));
    }

    private static string StatusLine(LedgerSnapshot snapshot)
    {
        if (snapshot.Session is not { } s) return SessionStrings.Get("NoSession");
        if (snapshot.InProgress)
            return SessionStrings.Format("InProgressSince", s.StartedAt.LocalDateTime.ToString("t", CultureInfo.CurrentCulture));
        if (s.EndedAt is { } ended)
            return SessionStrings.Format("EndedAt", ended.LocalDateTime.ToString("g", CultureInfo.CurrentCulture));
        return SessionStrings.Format("Idle", s.LastActivityAt.LocalDateTime.ToString("g", CultureInfo.CurrentCulture));
    }

    /// <summary>Copy the pinned summary (or, with none pinned, the session so far) as plain text.</summary>
    [RelayCommand]
    private async Task CopySummary()
    {
        var ledger = _pinned ?? _latest;
        if (!ledger.HasLines)
        {
            CopyStatus = SessionStrings.Get("NothingToCopy");
            return;
        }
        await CopyToClipboardAsync(SessionFormat.SummaryText(ledger));
        CopyStatus = SessionStrings.Get("Copied");
    }

    /// <summary>Unpin the finished session's summary.</summary>
    [RelayCommand]
    private void DismissSummary()
    {
        _pinned = null;
        HasSummary = false;
        SummaryText = "";
        CopyStatus = "";
    }

    public override void Reset()
    {
        // A rebuilt engine replays the journal; its ledger's summaries are new objects but not live ones.
        _signature = "";
        _seenSummary = null;
        _latest = LedgerSnapshot.Empty;
        Rows.Clear();
    }
}

/// <summary>One ledger category as the Session card lists it.</summary>
public sealed class SessionCategoryRow
{
    public SessionCategoryRow(LedgerCategoryTotal total)
    {
        Name = total.Category.DisplayName();
        IsSpending = !total.Category.IsEarning();
        Value = SessionFormat.Credits(IsSpending ? -total.Total : total.Total);
        Rate = SessionFormat.PerHour(total.PerHour) ?? "";
    }

    /// <summary>The category's localized name.</summary>
    public string Name { get; }

    /// <summary>Its total; outgoings are shown negative.</summary>
    public string Value { get; }

    /// <summary>Its own credits per hour, or empty when it has none.</summary>
    public string Rate { get; }

    /// <summary>True for running costs, losses and investment.</summary>
    public bool IsSpending { get; }
}
