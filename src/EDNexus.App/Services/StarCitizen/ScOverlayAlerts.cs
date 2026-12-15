namespace EDNexus.App.Services.StarCitizen;

/// <summary>
/// Short-lived alert lines for the Star Citizen overlay, so a spoken alert can also flash on the HUD. Each
/// line stays for <see cref="Lifetime"/>; repeating a line restarts its time. Thread-safe: alerts may be
/// raised off the UI thread and read on it.
/// </summary>
public sealed class ScOverlayAlerts
{
    /// <summary>How long an alert line stays on the overlay unless a lifetime is given.</summary>
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromSeconds(8);

    /// <summary>At most this many alert lines are shown at once; the newest win.</summary>
    public const int MaxLines = 3;

    private readonly TimeProvider _clock;
    private readonly List<(string Text, DateTimeOffset Expires)> _lines = [];
    private readonly object _lock = new();

    /// <summary>Creates an empty queue.</summary>
    /// <param name="clock">The clock expiry is measured against; the system clock when null.</param>
    /// <param name="lifetime">How long each line stays; <see cref="DefaultLifetime"/> when null.</param>
    public ScOverlayAlerts(TimeProvider? clock = null, TimeSpan? lifetime = null)
    {
        _clock = clock ?? TimeProvider.System;
        Lifetime = lifetime is { } l && l > TimeSpan.Zero ? l : DefaultLifetime;
    }

    /// <summary>How long each line stays on the overlay.</summary>
    public TimeSpan Lifetime { get; }

    /// <summary>Queues a line. Blank text is ignored; text already showing moves to the top with a fresh lifetime.</summary>
    public void Add(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var line = text.ReplaceLineEndings(" ").Trim();
        lock (_lock)
        {
            _lines.RemoveAll(l => string.Equals(l.Text, line, StringComparison.Ordinal));
            _lines.Add((line, _clock.GetUtcNow() + Lifetime));
            if (_lines.Count > MaxLines) _lines.RemoveRange(0, _lines.Count - MaxLines);
        }
    }

    /// <summary>The lines still showing, newest first. Expired lines are dropped.</summary>
    public IReadOnlyList<string> Current()
    {
        lock (_lock)
        {
            var now = _clock.GetUtcNow();
            _lines.RemoveAll(l => l.Expires <= now);
            if (_lines.Count == 0) return [];
            var result = new string[_lines.Count];
            for (var i = 0; i < _lines.Count; i++) result[i] = _lines[_lines.Count - 1 - i].Text;
            return result;
        }
    }

    /// <summary>Drops every line.</summary>
    public void Clear()
    {
        lock (_lock) _lines.Clear();
    }
}
