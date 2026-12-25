namespace Nexus.Core.Discord;

/// <summary>
/// Turns Discord's connection events into a few log lines, so a presence that does not show can be explained
/// from the app's log. Never logs what the presence says: it can hold the player's location and name.
/// </summary>
/// <remarks>
/// The client retries for as long as Discord is closed, and the activity changes often, so repeats are dropped: one
/// line per change of connection state, one when an activity starts or stops being shown, and one per distinct error
/// in a row. Discord's events arrive on the client's background thread.
/// </remarks>
internal sealed class DiscordConnectionLog(Action<string> write)
{
    private readonly object _gate = new();
    private string? _connection;
    private string? _activity = NoActivity;
    private string? _error;

    private const string NoActivity = "Discord: activity cleared.";

    /// <summary>Discord answered the handshake.</summary>
    public void Connected()
    {
        lock (_gate)
        {
            _error = null;
            Write(ref _connection, "Discord: connected.");
        }
    }

    /// <summary>The app has an activity to show. Discord may still answer it with an error.</summary>
    public void Shown()
    {
        lock (_gate) Write(ref _activity, "Discord: showing an activity.");
    }

    /// <summary>The app has nothing to show (any more).</summary>
    public void Cleared()
    {
        lock (_gate) Write(ref _activity, NoActivity);
    }

    /// <summary>Discord answered with an error.</summary>
    public void Rejected(string code, string? message)
    {
        lock (_gate) Write(ref _error, $"Discord: error {code}: {message}");
    }

    /// <summary>An open connection was closed.</summary>
    public void Closed(int code, string? reason)
    {
        lock (_gate) Write(ref _connection, $"Discord: connection closed ({code}: {reason}).");
    }

    /// <summary>No Discord app could be reached; the client keeps retrying.</summary>
    public void Unreachable()
    {
        lock (_gate) Write(ref _connection, "Discord: could not reach the Discord app; retrying.");
    }

    private void Write(ref string? last, string line)
    {
        if (line == last) return;
        last = line;
        write(line);
    }
}
