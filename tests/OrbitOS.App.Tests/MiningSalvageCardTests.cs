using Nexus.Core.Dashboard;
using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using SignalThread.Orbit.GameLog;
using StarCitizen.Community.Uex;

namespace OrbitOS.App.Tests;

/// <summary>The Mining and Salvage cards: signature lookup, price ranking, refinery notices and their place on the tabs.</summary>
public sealed class MiningSalvageCardTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static StarCitizenViewModel Create(OrbitOSSettings? settings = null)
    {
        settings ??= new OrbitOSSettings();
        return new StarCitizenViewModel(() => settings, saveSettings: () => { }) { Clock = () => T0 };
    }

    [Theory]
    [InlineData("3170", "Quantainium × 1")]
    [InlineData("10,755", "Gold × 3")]
    [InlineData("8,000 RS", "Ground-vehicle deposit × 2")]
    [InlineData("12000", "Ground-vehicle deposit × 3 or Hand-mining deposit × 4")]
    [InlineData("6755", "No single ore fits. The cluster may be mixed.")]
    [InlineData("", "")]
    [InlineData("99999999999999", "")]
    public void Rock_signature_names_the_ore_and_the_count(string typed, string expected)
    {
        var vm = Create();
        vm.RockSignature = "1"; // so that clearing the box is a change too
        vm.RockSignature = typed;
        Assert.Equal(expected, vm.RockResult);
    }

    [Theory]
    [InlineData("12,000", "Salvageable panels × 6")]
    [InlineData("1850", "Medium wreck debris")]
    [InlineData("1234", "No salvage fits that number.")]
    public void Wreck_signature_counts_panels(string typed, string expected)
    {
        var vm = Create();
        vm.WreckSignature = typed;
        Assert.Equal(expected, vm.WreckResult);
    }

    private static UexCommodityPrice Price(string commodity, int terminal, double sell, double? demand = null, int daysOld = 0)
        => new(0, commodity, null, terminal, "T" + terminal, null, null, null, 0, sell, null, null, demand, T0.AddDays(-daysOld));

    private static UexTerminal Terminal(int id, string system)
        => new(id, "T" + id, null, null, null, system, null, null, null, null, null, false, false, null);

    private static readonly ScMarketData Data = new(
        [Price("Gold", 1, 100), Price("Gold", 2, 300, demand: 50), Price("Gold", 3, 200), Price("Gold", 4, 90, daysOld: 45), Price("Gold (Ore)", 1, 999), Price("Iron", 1, 5000)],
        [Price("Gold (Ore)", 1, 40), Price("Gold (Ore)", 9, 0)],
        [new("Gold (Ore)", "R1", "Stanton", "HUR-L1", -3), new("Gold (Ore)", "R2", "Stanton", "ARC-L1", 7), new("Gold (Ore)", "R3", "Pyro", null, 0)],
        [Terminal(1, "Stanton"), Terminal(2, "Stanton"), Terminal(3, "Stanton"), Terminal(4, "Pyro")]);

    [Fact]
    public void Prices_are_ranked_per_star_system_with_raw_and_refined_apart()
    {
        var sections = ScMaterialMarket.Sections(Data, "Gold", 32, T0);

        Assert.Equal(["SELL REFINED", "SELL RAW", "REFINE AT (YIELD BONUS)"], sections.Select(s => s.Title));
        Assert.Equal(
            [
                new("T2 (Stanton)", "300/SCU", "32 SCU = 9,600 aUEC · buys 50 SCU"),
                new("T3 (Stanton)", "200/SCU", "32 SCU = 6,400 aUEC"),
                new("T4 (Pyro)", "90/SCU", "32 SCU = 2,880 aUEC · price is 45 days old"),
            ], sections[0].Rows);
        Assert.Equal(new ScMarketRow("T1 (Stanton)", "40/SCU", "32 SCU = 1,280 aUEC"), Assert.Single(sections[1].Rows));
        Assert.Equal([new("ARC-L1 (Stanton)", "+7%", ""), new("R3 (Pyro)", "0%", "")], sections[2].Rows);
    }

    [Fact]
    public void Places_that_left_the_live_game_are_not_recommended()
    {
        var data = Data with { Terminals = [Terminal(1, "Stanton"), Terminal(2, "Stanton") with { IsAvailable = false }, Terminal(3, "Stanton"), Terminal(4, "Pyro")] };
        Assert.Equal(["T3 (Stanton)", "T1 (Stanton)", "T4 (Pyro)"], ScMaterialMarket.Sections(data, "Gold", null, T0)[0].Rows.Select(r => r.Place));
    }

    [Fact]
    public async Task Picking_another_material_ranks_the_same_download()
    {
        var fetches = 0;
        var market = new ScMarketViewModel(["Gold", "Iron", "Ice"], () => { fetches++; return Task.FromResult<ScMarketData?>(Data); }, () => null, () => T0);
        Assert.Null(market.Best);

        await market.GetPricesCommand.ExecuteAsync(null);
        Assert.Equal("Gold 300/SCU at T2 (Stanton)", market.Best);
        market.Material = "Iron";
        Assert.Equal("SELL", Assert.Single(market.Sections).Title);
        market.Load = "10";
        Assert.Equal("10 SCU = 50,000 aUEC", market.Sections[0].Rows[0].Detail);
        market.Material = "Ice";

        Assert.Empty(market.Sections);
        Assert.Equal("UEX has no prices for Ice right now.", market.Status);
        Assert.Equal(1, fetches);
    }

    [Theory]
    [InlineData("1.5", "1.5 SCU = 7,500 aUEC")]
    [InlineData("-10", "")]
    [InlineData("ten", "")]
    public async Task Load_is_never_misread(string typed, string expected)
    {
        var market = new ScMarketViewModel(["Iron"], () => Task.FromResult<ScMarketData?>(Data), () => null, () => T0) { Load = typed };
        await market.GetPricesCommand.ExecuteAsync(null);
        Assert.Equal(expected, market.Sections[0].Rows[0].Detail);
    }

    [Fact]
    public async Task Prices_that_arrive_after_a_mode_switch_are_dropped()
    {
        var answer = new TaskCompletionSource<ScMarketData?>();
        var market = new ScMarketViewModel(["Gold"], () => answer.Task, () => null, () => T0);
        var pending = market.GetPricesCommand.ExecuteAsync(null);

        market.Clear();
        answer.SetResult(Data);
        await pending;

        Assert.Empty(market.Sections);
        Assert.False(market.Busy);
    }

    [Fact]
    public async Task Restarting_in_the_other_mode_clears_sample_prices_and_notices()
    {
        var dev = true;
        var settings = new OrbitOSSettings { GameLogPath = Path.Combine(Path.GetTempPath(), "no-such-game.log") };
        using var vm = new StarCitizenViewModel(() => settings, () => dev);
        vm.Start();
        vm.ApplyLogEvent(new HudNotification(T0, "Refinery work order completed", null));
        await vm.MiningMarket.GetPricesCommand.ExecuteAsync(null);
        Assert.NotEmpty(vm.MiningMarket.Sections);

        dev = false; // as Settings does it: stop, then start
        vm.Stop();
        vm.Start();

        Assert.Empty(vm.MiningMarket.Sections);
        Assert.Empty(vm.RefineryLines);
    }

    [Fact]
    public async Task Nothing_is_downloaded_while_online_lookups_are_off()
    {
        var vm = Create(new OrbitOSSettings { UseCommunityData = false });

        await vm.MiningMarket.GetPricesCommand.ExecuteAsync(null);
        await vm.SalvageMarket.GetPricesCommand.ExecuteAsync(null);

        Assert.Equal("Online lookups are off in Settings.", vm.MiningMarket.Status);
        Assert.Equal("Online lookups are off in Settings.", vm.SalvageMarket.Status);
    }

    [Fact]
    public void Finished_refinery_orders_are_listed_and_other_notifications_are_not()
    {
        var vm = Create();
        vm.ApplyLogEvent(new HudNotification(T0, "A Refinery Work Order has been Completed at Levski", null));
        vm.ApplyLogEvent(new HudNotification(T0, "Hangar Request Completed", null));

        Assert.EndsWith("A Refinery Work Order has been Completed at Levski", Assert.Single(vm.RefineryLines));
    }

    [Fact]
    public void Sample_market_has_prices_for_every_ore()
    {
        var data = ScSampleMarket.Create(T0);
        Assert.All(ScSignatures.Ores, o => Assert.Equal(3, ScMaterialMarket.Sections(data, o.Ore, null, T0).Count));
    }

    private static DashboardSettings SavedLayout() => new()
    {
        ActiveWorkspaceId = StarCitizenViewModel.MiningTab,
        Workspaces =
        [
            new Workspace { Id = StarCitizenViewModel.OverviewTab, Name = "Overview", Cards = [new CardLayout { Id = "sc.pilot" }] },
            new Workspace { Id = StarCitizenViewModel.MiningTab, Name = "Mining", Cards = [new CardLayout { Id = "sc.flight", Order = 0 }, new CardLayout { Id = "sc.location", Order = 1 }] },
        ],
    };

    [Fact]
    public void A_saved_mining_tab_gains_the_mining_card_on_top_once()
    {
        var settings = new OrbitOSSettings { Dashboard = SavedLayout() };
        var vm = Create(settings);
        Assert.Equal(["sc.mining", "sc.flight", "sc.location"], vm.Cards.Take(3).Select(c => c.Id));

        // Removed by the player: a restart does not bring it back.
        settings.Dashboard = SavedLayout();
        Assert.DoesNotContain(Create(settings).Cards, c => c.Id == "sc.mining");
    }

    [Fact]
    public void Mining_and_salvage_tabs_lead_with_their_own_card()
    {
        var tabs = StarCitizenViewModel.DefaultDashboard().Workspaces;
        Assert.Equal("sc.mining", tabs.Single(t => t.Id == StarCitizenViewModel.MiningTab).Cards[0].Id);
        Assert.Equal("sc.salvage", tabs.Single(t => t.Id == StarCitizenViewModel.SalvageTab).Cards[0].Id);
    }
}
