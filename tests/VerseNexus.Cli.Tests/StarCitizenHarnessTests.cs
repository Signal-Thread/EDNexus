using VerseNexus.Cli;

namespace VerseNexus.Cli.Tests;

/// <summary>
/// Argument-parsing smoke tests for the harness. Only the offline paths: Game.log replay and the usage errors
/// that return before any network or telemetry call. Console output is redirected, so these tests stay in one
/// class (xUnit runs a class's tests one at a time).
/// </summary>
public sealed class StarCitizenHarnessTests : IDisposable
{
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "session.log");

    private readonly TextWriter _out = Console.Out;
    private readonly TextWriter _err = Console.Error;
    private readonly StringWriter _stdout = new();
    private readonly StringWriter _stderr = new();

    public StarCitizenHarnessTests()
    {
        Console.SetOut(_stdout);
        Console.SetError(_stderr);
    }

    public void Dispose()
    {
        Console.SetOut(_out);
        Console.SetError(_err);
    }

    [Theory]
    [InlineData("--sc-log")]
    [InlineData("--sc-log", "--events")]
    [InlineData("--sc-ship")]
    [InlineData("--sc-ship", "--events")]
    [InlineData("--sc-telemetry", "--dump")]
    [InlineData("--sc", "--sc-log")]
    public async Task Missing_values_are_usage_errors(params string[] args)
    {
        Assert.Equal(2, await StarCitizenHarness.RunAsync(args));
        Assert.Contains("Usage error", _stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_game_log_exits_1()
    {
        var missing = Path.Combine(Path.GetTempPath(), "versenexus-cli-tests-" + Guid.NewGuid().ToString("N"), "Game.log");
        Assert.Equal(1, await StarCitizenHarness.RunAsync(["--sc-log", missing]));
        Assert.Contains("Could not locate", _stderr.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData]
    [InlineData("--sc")]
    public async Task Replays_a_game_log(params string[] prefix)
    {
        Assert.True(File.Exists(Fixture), Fixture);
        Assert.Equal(0, await StarCitizenHarness.RunAsync([.. prefix, "--sc-log", Fixture, "--events"]));
        var output = _stdout.ToString();
        Assert.Contains($"Game.log: {Fixture}", output, StringComparison.Ordinal);
        Assert.Matches(@"Replayed [1-9]\d* events\.", output);
        Assert.Contains("== Star Citizen session (EXPERIMENTAL) ==", output, StringComparison.Ordinal);
    }
}
