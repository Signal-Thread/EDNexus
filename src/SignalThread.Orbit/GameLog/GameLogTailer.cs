using System.Text;

namespace SignalThread.Orbit.GameLog;

/// <summary>
/// Follows one Game.log by polling: each <see cref="Poll"/> reads whatever was appended since the last call
/// and returns the events it completes. Star Citizen rewrites Game.log from scratch on every launch, so a
/// file that shrinks (or whose first line changes) is treated as a new session: the tailer starts over at
/// offset 0 and reports <see cref="SessionRestarted"/>.
/// The file is opened with full sharing, briefly, on each poll; the game keeps writing undisturbed.
/// </summary>
public sealed class GameLogTailer
{
    private readonly GameLogParser _parser = new();
    private long _offset;
    private string _carry = "";
    private string? _firstLine;

    /// <summary>Creates a tailer for <paramref name="path"/>. Nothing is read until the first <see cref="Poll"/>.</summary>
    public GameLogTailer(string path) => Path = path;

    /// <summary>The Game.log being followed.</summary>
    public string Path { get; }

    /// <summary>True when the last <see cref="Poll"/> started over because the game began a new log.</summary>
    public bool SessionRestarted { get; private set; }

    /// <summary>
    /// Why the last <see cref="Poll"/> could not open the log, or null when it could: a <see cref="FileNotFoundException"/>
    /// or <see cref="DirectoryNotFoundException"/> when there is none, anything else when it is there but not readable.
    /// </summary>
    public Exception? OpenError { get; private set; }

    /// <summary>
    /// Reads everything new and returns the events it completes. A file that is missing or cannot be opened yields
    /// nothing; <see cref="OpenError"/> says why.
    /// </summary>
    public IReadOnlyList<GameLogEvent> Poll()
    {
        SessionRestarted = false;
        OpenError = null;
        var events = new List<GameLogEvent>();
        FileStream fs;
        try
        {
            fs = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            OpenError = ex;
            return events;
        }

        using (fs)
        {
            var first = ReadFirstLine(fs);
            if (fs.Length < _offset || (_firstLine is not null && first is not null && first != _firstLine))
            {
                _offset = 0;
                _carry = "";
                _parser.Reset();
                SessionRestarted = true;
            }
            _firstLine = first;
            if (fs.Length == _offset) return events;

            fs.Seek(_offset, SeekOrigin.Begin);
            var buffer = new byte[fs.Length - _offset];
            var read = 0;
            while (read < buffer.Length)
            {
                var n = fs.Read(buffer, read, buffer.Length - read);
                if (n == 0) break;
                read += n;
            }
            _offset += read;

            var text = _carry + Encoding.UTF8.GetString(buffer, 0, read);
            var lastNl = text.LastIndexOf('\n');
            if (lastNl < 0) { _carry = text; return events; }
            _carry = text[(lastNl + 1)..];
            foreach (var line in text[..lastNl].Split('\n'))
                events.AddRange(_parser.Feed(line));
        }
        return events;
    }

    /// <summary>Polls every <paramref name="interval"/> until cancelled, handing each event to <paramref name="onEvent"/>.</summary>
    public async Task RunAsync(Action<GameLogEvent> onEvent, TimeSpan interval, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(interval);
        do
        {
            foreach (var e in Poll()) onEvent(e);
        } while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
    }

    /// <summary>Replays a whole Game.log (or a backup from <c>logbackups</c>) and returns its events.</summary>
    public static IReadOnlyList<GameLogEvent> ReadAll(string path)
    {
        var parser = new GameLogParser();
        var events = new List<GameLogEvent>();
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs, Encoding.UTF8);
        while (reader.ReadLine() is { } line) events.AddRange(parser.Feed(line));
        events.AddRange(parser.Flush());
        return events;
    }

    private static string? ReadFirstLine(FileStream fs)
    {
        if (fs.Length == 0) return null;
        fs.Seek(0, SeekOrigin.Begin);
        var buf = new byte[(int)Math.Min(256, fs.Length)];
        var n = fs.Read(buf, 0, buf.Length);
        var s = Encoding.UTF8.GetString(buf, 0, n);
        var nl = s.IndexOf('\n');
        return nl >= 0 ? s[..nl] : (n == buf.Length ? s : null);
    }
}
