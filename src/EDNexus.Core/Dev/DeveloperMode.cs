using SignalThread.Elite.Journal;

namespace EDNexus.Core.Dev;

/// <summary>
/// Developer-mode coordinator: holds the per-card <see cref="JournalSampleSource"/>s and, on demand,
/// publishes a fresh batch of random-but-valid events onto a bus so the whole UI can be exercised
/// without the game running. Intended for the app's dev toggle; it never touches state directly.
/// </summary>
public sealed class DeveloperMode
{
    public IReadOnlyList<JournalSampleSource> Sources { get; } = new JournalSampleSource[]
    {
        // First: its jump gives the Route card a fresh start system, and the Location sample straight after
        // moves the commander again, so a full reshuffle still ends in Location's docked or in-flight state.
        new RouteSampleSource(),
        new LocationSampleSource(),
        // Straight after Location: its FSDJump moves the commander, so it must run before the
        // sources that dock them somewhere (colonisation, market).
        new PowerplaySampleSource(),
        // Also before the docking sources: its jumps move the commander into the sample survey region.
        new RegionSurveySampleSource(),
        new SurfacePositionSampleSource(),
        new ShipSampleSource(),
        new MaterialsSampleSource(),
        new OnFootMaterialsSampleSource(),
        new CargoSampleSource(),
        new ColonisationSampleSource(),
        new ColonisationProjectsSampleSource(),
        new ShoppingListSampleSource(),
        new MarketSampleSource(),
        new CarrierSampleSource(),
        new ExobiologySampleSource(),
        // Only on request (Settings → Developer Options): it replaces the exploration sample's landing.
        new ExobioSamplingSampleSource(),
        // Only on request (the card's own 🎲), for the same reason.
        new GroundTargetsSampleSource(),
        new MissionsSampleSource(),
        new RamTahSampleSource(),
        new SiteSurveySampleSource(),
        new CommunityGoalSampleSource(),
        new RanksSampleSource(),
        new BountiesSampleSource(),
        new StatisticsSampleSource(),
        new MiningSampleSource(),
        new OverlayVoiceSampleSource(),
        new RadioSampleSource(),
        // Before the session samples: the exploration sample ends in an unpopulated system (no factions,
        // as in the game), so the Factions card's own 🎲 is the way to see a populated one.
        new FactionsSampleSource(),
        // Last but one: it ends with a Shutdown, so the session it plays is the one left on the card.
        new SessionSampleSource(),
        // After the Session sample: the exploration totals reset when a session starts, and the Session
        // sample opens one. This source sends no LoadGame, so it leaves the Session card's session alone.
        new ExplorationSessionSampleSource(),
        // Last: a burst of one activity's events, so the mode detector has something fresh to react to.
        new ModesSampleSource(),
    };

    /// <summary>
    /// Publish a random state onto <paramref name="bus"/>. With <paramref name="cardKey"/> null every
    /// card is reshuffled; otherwise only the matching card's source runs.
    /// </summary>
    public void Randomize(JournalEventBus bus, Random rng, string? cardKey = null)
    {
        // Say who this is before anything else: only the ship and session samples load a commander, and
        // switching to one partway would clear what the earlier samples had filled in.
        if (cardKey is null) Publish(bus, SamplePools.CommanderLine(rng));

        foreach (var source in Sources)
        {
            if (cardKey is not null && !string.Equals(source.CardKey, cardKey, StringComparison.OrdinalIgnoreCase))
                continue;
            if (cardKey is null && !source.InFullReshuffle) continue;

            foreach (var line in source.Sample(rng)) Publish(bus, line);
        }
    }

    private static void Publish(JournalEventBus bus, string line)
    {
        if (JournalEntry.TryParse(line, historical: false, out var entry)) bus.Publish(entry);
    }
}
