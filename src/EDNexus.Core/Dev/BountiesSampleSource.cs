using System.Text.Json.Nodes;

namespace EDNexus.Core.Dev;

/// <summary>
/// Developer-mode sample for the Bounties card: clears the record with a global payoff, then commits
/// a random spread of crimes across several factions in the update 4.5 shape (<c>Jurisdictions</c>
/// with a <c>Confirmed</c> flag), and sometimes confirms one faction's unconfirmed crimes.
/// </summary>
public sealed class BountiesSampleSource : JournalSampleSource
{
    public override string CardKey => "bounties";
    public override string DisplayName => "Bounties";

    private static readonly string[] Factions =
    {
        "Blue Society of Ross 128", "Partnership of Wolf 359", "Sol Workers' Party", "Eranin Defence Force",
        "Alliance Union of Lave", "Achenar Imperial Guard", "Free Traders of Diaso", "Kremainn Fleet",
    };

    private static readonly string[] BountyCrimes = { "onFoot_assault", "onFoot_murder", "assault", "murder", "piracy" };
    private static readonly string[] FineCrimes = { "onFoot_recklessEndangerment", "fireInNoFireZone", "trespass", "illegalCargo" };

    public override IReadOnlyList<string> Sample(Random rng)
    {
        var lines = new List<string>
        {
            Event("CrimeBountyPayoff", o =>
            {
                o["WasGlobalPayoff"] = 1;
                o["Jurisdictions"] = new JsonArray();
            }),
        };

        // Sometimes a clean record, so the empty card gets exercised too.
        if (rng.Next(100) < 10) return lines;

        var factions = Factions.OrderBy(_ => rng.Next()).Take(rng.Next(1, Factions.Length + 1)).ToList();
        string? unconfirmed = null;
        var pending = new Dictionary<string, (long Bounty, long Fine)>();
        foreach (var faction in factions)
        {
            var id = 72057600000000000L + rng.Next(1_000_000);
            for (var crimes = rng.Next(1, 6); crimes > 0; crimes--)
            {
                var isBounty = rng.Next(100) < 65;
                var confirmed = rng.Next(100) < 75;
                long amount = isBounty ? rng.Next(1, 60) * 1000 : rng.Next(1, 20) * 100;
                if (!confirmed)
                {
                    unconfirmed = faction;
                    pending.TryGetValue(faction, out var p);
                    pending[faction] = isBounty ? (p.Bounty + amount, p.Fine) : (p.Bounty, p.Fine + amount);
                }
                lines.Add(Event("CommitCrime", o =>
                {
                    o["CrimeType"] = Pick(rng, isBounty ? BountyCrimes : FineCrimes);
                    o["Jurisdictions"] = new JsonArray(new JsonObject
                    {
                        ["Type"] = "Faction",
                        ["Name"] = faction,
                        ["FactionID"] = id,
                        [isBounty ? "Bounty" : "Fine"] = amount,
                        ["Confirmed"] = confirmed,
                        ["Hostile"] = rng.Next(2) == 0,
                    });
                }));
            }
        }

        // Half the time, an authority scan confirms everything one faction had pending.
        if (unconfirmed is not null && rng.Next(2) == 0)
        {
            lines.Add(Event("CrimeConfirm", o => o["Jurisdictions"] = new JsonArray(new JsonObject
            {
                ["Type"] = "Faction",
                ["Name"] = unconfirmed,
                ["ConfirmedBounty"] = pending[unconfirmed].Bounty,
                ["ConfirmedFine"] = pending[unconfirmed].Fine,
            })));
        }

        return lines;
    }
}
