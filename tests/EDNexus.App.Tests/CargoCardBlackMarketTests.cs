using EDNexus.App.ViewModels;
using EDNexus.Core;
using EDNexus.Core.State;
using EDNexus.Core.Stations;

namespace EDNexus.App.Tests;

/// <summary>The cargo card's stolen marks and its nearest black market lookup.</summary>
public sealed class CargoCardBlackMarketTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednexus-cargocard-" + Guid.NewGuid().ToString("N"));
    private readonly EngineHost _host;
    private readonly FakeFinder _finder = new();

    public CargoCardBlackMarketTests()
    {
        Directory.CreateDirectory(_dir);
        _host = new EngineHost(_dir);   // never started
    }

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private CargoCardViewModel Card() => new(new DashboardContext(
        () => _host, () => false, new Random(3), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!), _finder);

    private static CommanderState Hold(string system, string? ship, params (string Name, int Count, int Stolen)[] items)
    {
        var s = new CommanderState { StarSystem = system, Ship = ship, CargoTons = items.Sum(i => i.Count) };
        foreach (var (name, count, stolen) in items)
        {
            s.Cargo[name] = count;
            if (stolen > 0) s.CargoStolen[name] = stolen;
        }
        return s;
    }

    [Fact]
    public void Stolen_lines_are_marked_and_the_black_market_row_shows()
    {
        var card = Card();
        card.Update(Hold("Kali", "cobramkiii", ("Gold", 20, 5), ("Silver", 10, 0), ("Tea", 4, 4)));

        Assert.True(card.HasStolen);
        Assert.Contains("9 t stolen", card.CargoSummary);
        Assert.Equal("5 stolen", card.Cargo.Single(c => c.Name == "Gold").StolenLabel);
        Assert.Equal("stolen", card.Cargo.Single(c => c.Name == "Tea").StolenLabel);
        Assert.False(card.Cargo.Single(c => c.Name == "Silver").HasStolen);
    }

    [Fact]
    public void A_clean_hold_hides_the_black_market_row()
    {
        var card = Card();
        card.Update(Hold("Kali", null, ("Gold", 20, 0)));

        Assert.False(card.HasStolen);
        Assert.DoesNotContain("stolen", card.CargoSummary);
    }

    [Fact]
    public async Task Finds_the_nearest_black_market_from_the_current_system_with_the_ships_pad()
    {
        var card = Card();
        card.Update(Hold("Kali", "type9", ("Gold", 20, 20)));   // a Type-9 needs a large pad

        await card.FindBlackMarketCommand.ExecuteAsync(null);

        var q = Assert.Single(_finder.Queries);
        Assert.Equal("black-market", q.Service.Id);
        Assert.Equal("Kali", q.ReferenceSystem);
        Assert.True(q.RequireLargePad);
        Assert.Equal("Kolmogorov City", card.BlackMarket?.Station);
        Assert.False(card.Busy);
    }

    [Fact]
    public async Task Jumping_away_drops_the_old_answer()
    {
        var card = Card();
        card.Update(Hold("Kali", null, ("Gold", 20, 20)));
        await card.FindBlackMarketCommand.ExecuteAsync(null);
        Assert.NotNull(card.BlackMarket);

        card.Update(Hold("Sol", null, ("Gold", 20, 20)));

        Assert.Null(card.BlackMarket);
        Assert.Equal("", card.BlackMarketStatus);
    }

    [Fact]
    public async Task Nothing_found_says_so()
    {
        _finder.Empty = true;
        var card = Card();
        card.Update(Hold("Kali", null, ("Gold", 20, 20)));

        await card.FindBlackMarketCommand.ExecuteAsync(null);

        Assert.Null(card.BlackMarket);
        Assert.Equal("No black market found near Kali.", card.BlackMarketStatus);
    }

    private sealed class FakeFinder : IStationServiceFinder
    {
        public List<StationServiceQuery> Queries { get; } = new();
        public bool Empty { get; set; }
        public string SourceName => "Fake";

        public Task<StationServiceSearch> FindAsync(StationServiceQuery query, CancellationToken ct = default)
        {
            Queries.Add(query);
            return Task.FromResult(StationServiceSearch.Ok(Empty
                ? Array.Empty<StationServiceResult>()
                : new[] { new StationServiceResult("Kali", "Kolmogorov City", 0, 7, "Coriolis Starport", false, true, null, null) }));
        }
    }
}
