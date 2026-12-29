using EDNexus.App;
using EDNexus.App.Telemetry;
using EDNexus.Core.Goals;
using EDNexus.Core.Market;
using EDNexus.Core.Mining;
using EDNexus.Core.Settings;
using EDNexus.Core.State;
using SignalThread.Elite.Journal;

namespace EDNexus.App.Tests;

/// <summary>
/// Developer mode fabricates journal events through the real pipeline and is documented as never
/// persisted: nothing the dashboard learns from them may reach the settings file.
/// </summary>
public sealed class DeveloperModePersistenceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednexus-apptest-" + Guid.NewGuid().ToString("N"));
    private readonly Bootstrap _boot;

    public DeveloperModePersistenceTests()
    {
        Directory.CreateDirectory(_dir);
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        _boot = new Bootstrap(store, new AppSettings(), new CrashReporting());
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private bool SettingsFileExists => File.Exists(Path.Combine(_dir, "settings.json"));

    [Fact]
    public void Mining_InDeveloperMode_IsNotLearnedCountedOrSaved()
    {
        Assert.True(_boot.Dev.Available, "developer tools are compiled out; this test cannot exercise the guard");
        _boot.Dev.Enabled = true;

        MineGold(_boot);
        _boot.Mining.Flush();

        Assert.Empty(_boot.Settings.Mining.KnownPrices);
        Assert.Equal(0, _boot.Settings.Mining.SessionUnits);
        Assert.False(SettingsFileExists);
    }

    [Fact]
    public void Mining_Live_IsSavedWhenTheAppCloses()
    {
        _boot.Dev.Enabled = false;

        MineGold(_boot);
        _boot.Mining.Flush();   // no dispatcher runs here, as when the window has just closed

        var saved = new SettingsStore(Path.Combine(_dir, "settings.json")).Load().Mining;
        Assert.Equal(9400, saved.KnownPrices["gold"]);
        Assert.Equal(1, saved.SessionUnits);
        Assert.Equal(9400, saved.SessionValue);
    }

    private static void MineGold(Bootstrap boot)
    {
        var bus = new JournalEventBus();
        var state = new CommanderState();
        boot.Mining.Attach(new MiningTracker(bus), new MarketTracker(bus), state);
        foreach (var json in new[]
        {
            """{ "timestamp":"2026-09-09T17:00:00Z", "event":"Market", "MarketID":1, "Items":[ { "Name":"$gold_name;", "MeanPrice":9400 } ] }""",
            """{ "timestamp":"2026-09-09T17:47:30Z", "event":"MiningRefined", "Type":"$gold_name;", "Type_Localised":"Gold" }""",
        })
        {
            Assert.True(JournalEntry.TryParse(json, historical: false, out var e));
            bus.Publish(e);
        }
    }

    [Fact]
    public void ApplyGoals_Live_IsPersisted()
    {
        _boot.Dev.Enabled = false;
        var goals = new GoalsSettings { Goals = { new Goal { Id = "g1", Title = "Reach Colonia" } }, ActiveGoalId = "g1" };

        _boot.ApplyGoals(goals);

        Assert.Same(goals, _boot.Settings.Goals);
        Assert.True(SettingsFileExists);
    }

    [Fact]
    public void ApplyGoals_InDeveloperMode_IsNotSaved()
    {
        Assert.True(_boot.Dev.Available, "developer tools are compiled out; this test cannot exercise the guard");
        _boot.Dev.Enabled = true;

        _boot.ApplyGoals(new GoalsSettings { Goals = { new Goal { Id = "g1", Title = "Fabricated" } } });

        Assert.Empty(_boot.Settings.Goals.Goals);
        Assert.False(SettingsFileExists);
    }

    [Fact]
    public void ColonisationSharedLookup_DefaultsOn_SoExistingBehaviourIsKept()
        => Assert.True(new AppSettings().Colonisation.SharedProjectLookup);
}
