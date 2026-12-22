using SignalThread.Elite.Journal;
using EDNexus.Core.State;

namespace EDNexus.Core.Carrier;

/// <summary>
/// Decides whether a carrier event is about the commander's own fleet carrier, the same way
/// <see cref="StateTracker"/> does: a squadron carrier never is, and once the own carrier's id is known
/// an event naming a different id is not either. An event that names no id is taken as the own carrier's
/// (several carrier events only ever concern the owner's).
/// </summary>
public static class OwnCarrier
{
    /// <summary>The <c>CarrierType</c> the journal gives a squadron carrier.</summary>
    public const string SquadronCarrierType = "SquadronCarrier";

    /// <summary>True when <paramref name="e"/> is about a squadron carrier.</summary>
    public static bool IsSquadron(JournalEntry e)
        => string.Equals(e.GetString("CarrierType"), SquadronCarrierType, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="e"/> concerns the commander's own carrier (see the type remarks).</summary>
    public static bool Matches(JournalEntry e, CommanderState state)
    {
        if (IsSquadron(e)) return false;
        return state.CarrierId is not long mine || e.GetInt64("CarrierID") is not long id || id == mine;
    }
}
