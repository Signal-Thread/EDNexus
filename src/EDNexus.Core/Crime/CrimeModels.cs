namespace EDNexus.Core.Crime;

/// <summary>
/// What one faction holds against the commander: the bounty and fines outstanding, and how much of
/// each is still unconfirmed. Since update 4.5 a crime can be logged unconfirmed and only becomes
/// confirmed after an authority scan (<c>CrimeConfirm</c>); both kinds count towards the totals.
/// </summary>
/// <param name="Faction">The faction (jurisdiction) name as the journal gives it.</param>
/// <param name="Bounty">Bounty outstanding, in credits, confirmed or not.</param>
/// <param name="Fine">Fines outstanding, in credits, confirmed or not.</param>
/// <param name="UnconfirmedBounty">The part of <paramref name="Bounty"/> not yet confirmed.</param>
/// <param name="UnconfirmedFine">The part of <paramref name="Fine"/> not yet confirmed.</param>
/// <param name="Crimes">How many crimes went into these figures since the record was last cleared.</param>
/// <param name="LastCrime">When the most recent of those crimes was committed.</param>
public sealed record CrimeJurisdiction(
    string Faction,
    long Bounty,
    long Fine,
    long UnconfirmedBounty,
    long UnconfirmedFine,
    int Crimes,
    DateTimeOffset LastCrime)
{
    /// <summary>Bounty plus fines: what clearing this faction would cost.</summary>
    public long Total => Bounty + Fine;

    /// <summary>True while any part of the bounty or fines is still waiting for an authority scan.</summary>
    public bool HasUnconfirmed => UnconfirmedBounty > 0 || UnconfirmedFine > 0;
}
