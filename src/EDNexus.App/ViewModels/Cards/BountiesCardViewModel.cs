using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using EDNexus.Core.Crime;
using EDNexus.Core.State;

namespace EDNexus.App.ViewModels;

/// <summary>
/// Bounties: a running tally of the bounties and fines on the commander, the five factions holding
/// the most against them, and what this session added. Built from the update 4.5 crime events by
/// <see cref="CrimeTracker"/>, which also reads older journals, so a bounty picked up last week still counts.
/// </summary>
/// <remarks>
/// Every player-facing string comes from <see cref="BountiesText"/>. A faction whose crimes are still
/// waiting for an authority scan says how much of its total is unconfirmed.
/// </remarks>
public sealed partial class BountiesCardViewModel : CardViewModel
{
    /// <summary>How many factions the card lists.</summary>
    public const int TopCount = 5;

    private string _signature = "";
    private long _bounty;
    private long _fines;

    public BountiesCardViewModel(DashboardContext context) : base(context, "bounties", BountiesText.Title, 452) { }

    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _totalBounty = "";
    [ObservableProperty] private string _totalFines = "";
    [ObservableProperty] private string _session = "";
    [ObservableProperty] private bool _hasRecord;
    [ObservableProperty] private string _more = "";
    [ObservableProperty] private bool _hasMore;

    /// <summary>The factions with the largest totals, largest first.</summary>
    public ObservableCollection<BountyRow> Factions { get; } = new();

    // Static labels, bound directly so the view holds no English of its own.
    public string BountyLabel => BountiesText.BountyLabel;
    public string FinesLabel => BountiesText.FinesLabel;
    public string SessionLabel => BountiesText.SessionLabel;
    public string TopHeader => BountiesText.TopHeader;

    /// <inheritdoc />
    protected override string BuildCollapsedSummary()
        => HasRecord
            ? JoinSummary(BountiesText.Format(BountiesText.RowDetailFormat, _bounty, _fines), Summary)
            : BountiesText.CleanRecord;

    public override void Update(CommanderState s)
    {
        var crime = Context.Host.Crime;
        var all = crime.Jurisdictions;
        var sessionCrimes = crime.SessionCrimes;
        var sessionBounty = crime.SessionBounty;
        var sessionFines = crime.SessionFines;

        // The dashboard ticks four times a second; only rebuild when something actually moved.
        var signature = string.Join("|", all.Select(j => $"{j.Faction}:{j.Bounty}:{j.Fine}:{j.UnconfirmedBounty}:{j.UnconfirmedFine}"))
                        + $"#{sessionCrimes}:{sessionBounty}:{sessionFines}";
        if (signature == _signature) return;
        _signature = signature;

        HasRecord = all.Count > 0;
        Summary = all.Count switch
        {
            0 => BountiesText.CleanRecord,
            1 => BountiesText.Format(BountiesText.FactionsOneFormat, 1),
            _ => BountiesText.Format(BountiesText.FactionsManyFormat, all.Count),
        };
        TotalBounty = BountiesText.Format(BountiesText.CreditsFormat, _bounty = all.Sum(j => j.Bounty));
        TotalFines = BountiesText.Format(BountiesText.CreditsFormat, _fines = all.Sum(j => j.Fine));
        Session = sessionCrimes == 0
            ? BountiesText.SessionNone
            : BountiesText.Format(BountiesText.SessionFormat, sessionCrimes, sessionBounty, sessionFines);

        Factions.Clear();
        foreach (var j in all.Take(TopCount)) Factions.Add(new BountyRow(j));

        HasMore = all.Count > TopCount;
        More = HasMore ? BountiesText.Format(BountiesText.MoreFormat, all.Count - TopCount) : "";
    }

    public override void Reset()
    {
        _signature = "";
        Factions.Clear();
        HasRecord = false;
        HasMore = false;
    }
}

/// <summary>One faction as the card renders it.</summary>
public sealed class BountyRow
{
    public BountyRow(CrimeJurisdiction j)
    {
        Faction = j.Faction;
        Total = BountiesText.Format(BountiesText.CreditsFormat, j.Total);
        Detail = BountiesText.Format(BountiesText.RowDetailFormat, j.Bounty, j.Fine);
        HasUnconfirmed = j.HasUnconfirmed;
        Unconfirmed = j.HasUnconfirmed
            ? BountiesText.Format(BountiesText.UnconfirmedFormat, j.UnconfirmedBounty + j.UnconfirmedFine)
            : "";
    }

    /// <summary>The faction holding the bounty or fine.</summary>
    public string Faction { get; }

    /// <summary>Bounty plus fines, as credits text.</summary>
    public string Total { get; }

    /// <summary>The split between bounty and fines.</summary>
    public string Detail { get; }

    /// <summary>True while part of the total waits for an authority scan.</summary>
    public bool HasUnconfirmed { get; }

    /// <summary>How much is unconfirmed, as text; empty when nothing is.</summary>
    public string Unconfirmed { get; }
}
