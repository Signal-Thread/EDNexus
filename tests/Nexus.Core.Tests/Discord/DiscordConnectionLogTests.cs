using Nexus.Core.Discord;
using Xunit;

namespace Nexus.Core.Tests.Discord;

public class DiscordConnectionLogTests
{
    private readonly List<string> _lines = [];
    private readonly DiscordConnectionLog _log;

    public DiscordConnectionLogTests() => _log = new DiscordConnectionLog(_lines.Add);

    [Fact]
    public void Retries_while_discord_is_closed_are_logged_once()
    {
        _log.Unreachable();
        _log.Unreachable();
        _log.Connected();
        _log.Unreachable();

        Assert.Equal(
        [
            "Discord: could not reach the Discord app; retrying.",
            "Discord: connected.",
            "Discord: could not reach the Discord app; retrying.",
        ], _lines);
    }

    [Fact]
    public void An_activity_is_logged_when_it_starts_and_stops_not_on_every_change()
    {
        _log.Cleared();   // nothing was shown yet
        _log.Shown();
        _log.Shown();
        _log.Cleared();
        _log.Shown();

        Assert.Equal(
        ["Discord: showing an activity.", "Discord: activity cleared.", "Discord: showing an activity."], _lines);
    }

    [Fact]
    public void A_repeated_error_is_logged_once_per_connection()
    {
        _log.Connected();
        _log.Rejected("InvalidPayload", "bad button");
        _log.Rejected("InvalidPayload", "bad button");
        _log.Closed(1000, "bye");
        _log.Connected();
        _log.Rejected("InvalidPayload", "bad button");

        Assert.Equal(
        [
            "Discord: connected.",
            "Discord: error InvalidPayload: bad button",
            "Discord: connection closed (1000: bye).",
            "Discord: connected.",
            "Discord: error InvalidPayload: bad button",
        ], _lines);
    }
}
