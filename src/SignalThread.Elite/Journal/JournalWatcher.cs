using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SignalThread.Internal;

namespace SignalThread.Elite.Journal;

/// <summary>
/// Tails the Elite Dangerous journal folder and republishes everything onto a
/// <see cref="JournalEventBus"/>:
/// <list type="bullet">
/// <item>the newest <c>Journal.*.log</c>, following appends, then every file the game starts after it, in
/// chronological order and each to its end;</item>
/// <item>the sidecar status files (<c>Status.json</c>, <c>Cargo.json</c>, <c>Market.json</c>, …)
/// whenever they change on disk.</item>
/// </list>
/// Polling (rather than <see cref="FileSystemWatcher"/>) is deliberate: the game holds the
/// journal open and flushes irregularly, and polling with shared read access is the approach
/// proven robust by existing tools.
/// </summary>
public sealed partial class JournalWatcher
{
    // Sidecar files the game rewrites in place. Each already contains an "event" field.
    private static readonly string[] StatusFiles =
    {
        "Status.json", "Cargo.json", "Market.json", "NavRoute.json", "Backpack.json",
        "ShipLocker.json", "Outfitting.json", "Shipyard.json", "ModulesInfo.json", "FCMaterials.json",
    };

    /// <summary>How many ticks a sidecar file that fails to read/parse is retried before waiting for its next rewrite.</summary>
    private const int MaxStatusAttempts = 10;

    /// <summary>A trailing line this large with no newline is garbage; skip it instead of re-reading it every tick.</summary>
    private const long MaxUnterminatedTailBytes = 16 * 1024 * 1024;

    private readonly string _dir;
    private readonly JournalEventBus _bus;
    private readonly TimeSpan _pollInterval;

    /// <summary>
    /// How many ticks in a row a journal file may fail to read while a newer one waits, before the rest of
    /// it is given up (30 seconds at the default interval). Order matters more than speed, so the newer file
    /// waits; but a file that never becomes readable must not end live tracking.
    /// </summary>
    private const int MaxFailedReads = 120;

    /// <summary>
    /// How many ticks an unfinished last line may stay unchanged once a newer file exists. Short, because the
    /// game closes a journal before it starts the next: the line is nearly always one a crash cut off.
    /// </summary>
    private const int MaxTailWaits = 4;

    /// <summary>
    /// How many ticks in a row the status files wait for a journal that can't be read when no newer file will
    /// end the wait (30 seconds at the default interval).
    /// </summary>
    private const int MaxStatusWaits = 120;

    /// <summary>What to do with a line.</summary>
    private enum ReadMode
    {
        /// <summary>Publish it as live play.</summary>
        Live,

        /// <summary>
        /// Publish it marked historical, so it can't fire voice/Discord/chimes or be re-uploaded to
        /// EDDN/Inara: what was there at the start of a Replay, and a shrunken file re-read from its start.
        /// </summary>
        History,

        /// <summary>Pass over it: it was there before watching began, and no replay was asked for.</summary>
        Skip,
    }

    /// <summary>How far a tick got with the journal.</summary>
    private enum Progress
    {
        /// <summary>Everything the game has finished writing has been published.</summary>
        CaughtUp,

        /// <summary>An unfinished file holds up a newer one, until it is finished or given up.</summary>
        Backlog,

        /// <summary>The folder or the newest file could not be read, and nothing limits how long that lasts.</summary>
        Unreadable,
    }

    /// <summary>
    /// A journal file and its place in time by name, fixed when it was listed. <paramref name="GameNamed"/> is
    /// false for a name the game doesn't use, such as a copy's; its time is then the modified time.
    /// </summary>
    internal sealed record JournalFile(string Path, string Name, DateTime WhenUtc, int Part, bool GameNamed) : IComparable<JournalFile>
    {
        public int CompareTo(JournalFile? other)
        {
            if (other is null) return 1;
            var order = WhenUtc.CompareTo(other.WhenUtc);
            if (order == 0) order = Part.CompareTo(other.Part);
            return order != 0 ? order : string.CompareOrdinal(Name, other.Name);
        }

        public bool SameFile(JournalFile other) => string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase);
    }

    // The file being read. Only one is open-ended at a time: the watcher moves on when this one is finished
    // and a newer one exists, so files that are still waiting have an offset of 0 by definition.
    private JournalFile? _current;

    // Byte offset in _current of the first byte NOT yet turned into an event: the start of the next (possibly
    // still half-written) line. It moves with each line, so a read that fails half-way resumes at the line it
    // failed in. Tracking bytes rather than decoded text means a partial line is simply re-read next tick,
    // and a multi-byte character split across two reads can't be corrupted.
    private long _position;

    // Lines of _current that were complete within its first _oldBytes bytes are not live; _oldMode says what
    // they are instead. The boundary is fixed when watching starts, not when the file is read to its end: the
    // game keeps writing meanwhile, and a file that is locked at first may be read much later.
    private long _oldBytes;
    private ReadMode _oldMode;

    // Files that are not waiting to be read: those on disk at the start, and those read since. Order alone
    // doesn't tell, because the newest file at the start need not have the latest name.
    private readonly HashSet<string> _handled = new(StringComparer.OrdinalIgnoreCase);

    // The UTC time in the first line of files, once that line is complete; null when it isn't a file header.
    private readonly Dictionary<string, DateTime?> _headers = new(StringComparer.OrdinalIgnoreCase);

    private bool _started;           // the starting point has been chosen
    private bool _replayRequested;
    private bool _replaying;         // inside Replay, which leaves live lines to RunAsync

    private int _failedReads;        // in a row without progress, while a newer file waited
    private int _tailWaits;          // ticks the unfinished last line has stayed the same, while a newer file waited
    private long _tailEnd;           // where that line ended
    private int _statusWaits;        // ticks in a row the status files waited for an unreadable journal

    private readonly Dictionary<string, StatusFileState> _statusStates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Opens a journal file for reading. Tests replace it to fail at a chosen byte.</summary>
    internal Func<string, Stream> OpenJournal { get; set; } =
        path => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>Per-sidecar-file bookkeeping: what was last handled and how many reads of it have failed.</summary>
    private sealed class StatusFileState
    {
        public (DateTime WriteUtc, long Length) Stamp;
        public bool Done;          // this stamp was parsed and published
        public int Attempts;       // reads of this stamp so far
        public bool Historical;    // first seen during Replay, so a retry must stay historical
    }

    /// <param name="journalDir">The journal folder, e.g. from <see cref="JournalPaths.Resolve"/>.</param>
    /// <param name="bus">Where events are published.</param>
    /// <param name="pollInterval">Time between polls; 250 ms by default.</param>
    public JournalWatcher(string journalDir, JournalEventBus bus, TimeSpan? pollInterval = null)
    {
        _dir = journalDir;
        _bus = bus;
        _pollInterval = pollInterval ?? TimeSpan.FromMilliseconds(250);
    }

    /// <summary>The folder being watched.</summary>
    public string Directory => _dir;

    /// <summary>
    /// Raised after each live poll, once the journal and every sidecar file have been read and their
    /// events published. Within one poll the journal's lines are published before the sidecars, so a
    /// subscriber that needs both (a journal event judged against the cargo hold, say) waits for this.
    /// Not raised during <see cref="Replay"/>, nor while journal lines known to exist can't be read yet: the
    /// sidecars then wait too, until the journal has been read or given up (or, when it is the newest file
    /// that can't be read, for 120 polls).
    /// </summary>
    public event Action? PollCompleted;

    /// <summary>
    /// Raised when a poll tick fails for a reason other than a transient file-sharing error, and when the
    /// rest of a journal file is given up (deleted, unreadable for too long, or cut off in the middle of a
    /// line) to go on with the next, so the host can log it. The loop keeps running afterwards: a bad file
    /// must not silently end watching.
    /// </summary>
    public event Action<Exception>? Error;

    /// <summary>
    /// Replays the latest journal file plus current sidecar files (all marked historical) to
    /// rebuild state, then leaves the read position at the end of the last complete line so
    /// <see cref="RunAsync"/> continues seamlessly. Older files are not replayed. Lines and files written from
    /// here on are live, and left to <see cref="RunAsync"/>, as is whatever can't be read now (that stays
    /// historical). Call once before <see cref="RunAsync"/> for a warm start.
    /// </summary>
    public void Replay()
    {
        _replayRequested = true;
        _started = false;
        // Whatever fails here, RunAsync's first ticks do, still marked historical rather than as if it were
        // happening now.
        foreach (var sf in StatusFiles) NoteStatusFile(sf, historical: true);
        if (ListJournals() is not { } files) return;
        Begin(files);
        if (_current is null) return;

        _replaying = true;
        try { ReadNewLines(_current.Path, CancellationToken.None); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LibraryFaults.Report("Journal: read", ex);
            return;   // the status files describe a moment the journal hasn't reached yet
        }
        finally { _replaying = false; }

        foreach (var sf in StatusFiles)
            EmitStatusFileSafe(sf, historical: true);
    }

    /// <summary>
    /// Publishes new events as the game writes them, until cancelled. Handlers run on the polling thread.
    /// Without a <see cref="Replay"/> first, it begins at the end of the newest file.
    /// </summary>
    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            Poll(ct);

            try { await Task.Delay(_pollInterval, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>One tick, for tests that drive the watcher themselves.</summary>
    internal void PollOnce() => Poll(CancellationToken.None);

    /// <summary>
    /// One watcher tick: pump the journal, then each sidecar file. Every step is isolated so one
    /// failing file can't stop the others or end the loop. The sidecars are left alone, not even marked as
    /// seen, while journal lines written before them may still be waiting.
    /// </summary>
    private void Poll(CancellationToken ct)
    {
        var progress = Progress.Unreadable;
        try { progress = PumpJournal(ct); }
        catch (Exception ex) { ReportError(ex); }
        if (ct.IsCancellationRequested) return;   // possibly with lines left, so the poll is not complete

        if (progress == Progress.Backlog) return;
        if (progress == Progress.CaughtUp) _statusWaits = 0;
        else if (_statusWaits < MaxStatusWaits) { _statusWaits++; return; }

        foreach (var sf in StatusFiles)
            EmitStatusFileSafe(sf, historical: false);

        try { PollCompleted?.Invoke(); }
        catch (Exception ex) { ReportError(ex); }
    }

    // A fault that recurs every 250 ms tick (or on every line of a bad file) is reported once a minute.
    // Keyed by exception type and throw site, not the message, which often embeds per-line data.
    private static readonly TimeSpan ErrorWindow = TimeSpan.FromMinutes(1);
    private const int MaxErrorKeys = 128;
    private readonly Dictionary<string, long> _reportedErrors = new(StringComparer.Ordinal);

    private void ReportError(Exception ex)
    {
        try
        {
            var trace = ex.StackTrace ?? "";
            var end = trace.IndexOf('\n');
            var key = $"{ex.GetType().FullName}|{(end < 0 ? trace : trace[..end])}";
            var now = Stopwatch.GetTimestamp();
            if (_reportedErrors.TryGetValue(key, out var last) && Stopwatch.GetElapsedTime(last, now) < ErrorWindow) return;
            if (_reportedErrors.Count >= MaxErrorKeys) _reportedErrors.Clear();
            _reportedErrors[key] = now;
            Error?.Invoke(ex);
        }
        catch { /* a faulty logger must not kill the watcher */ }
    }

    /// <summary>
    /// Reads the current file to its end, then each newer one in turn. A newer file is opened only when the one
    /// before it is finished or given up, so nothing is skipped and events keep their order.
    /// </summary>
    private Progress PumpJournal(CancellationToken ct)
    {
        // Listed before anything is read: the game finishes a journal before it creates the next, so once a
        // newer file is on the list, reading the current one to its end gets everything.
        if (ListJournals() is not { } files) return Progress.Unreadable;
        if (!_started) Begin(files);

        while (true)
        {
            var next = NextOf(files);
            if (_current is not null
                && ReadCurrent(files, newerWaits: next is not null, ct) is not Progress.CaughtUp and var progress) return progress;
            if (next is null) return Progress.CaughtUp;
            if (ct.IsCancellationRequested) return Progress.Backlog;
            MoveTo(next);   // it appeared while watching, so all of it is live
        }
    }

    /// <summary>
    /// The oldest file that appeared while watching and is newer than the current one, or null. Names hold local
    /// time, which goes back an hour when daylight saving time ends, so a file whose name looks older counts if
    /// its header says it is newer. One that is older by both is an old file put back, and must not be published
    /// as live; nor must a copy, which has a name the game doesn't use.
    /// </summary>
    private JournalFile? NextOf(List<JournalFile> files)
        => files.Where(f => f.GameNamed && !_handled.Contains(f.Name)
                && (f.CompareTo(_current) > 0 || HeaderTime(f) > HeaderTime(_current!)))
            .Min(Comparer<JournalFile>.Create((x, y) => ByHeader(x).CompareTo(ByHeader(y))));

    /// <summary>
    /// The newest file on disk. Headers are read only for files that a change of the local clock (daylight
    /// saving time, another time zone) could have put in the wrong order.
    /// </summary>
    private JournalFile NewestOf(List<JournalFile> files)
    {
        var newest = files.FindLast(f => f.GameNamed) ?? files[^1];
        var close = files.FindAll(f => f.WhenUtc >= newest.WhenUtc.AddDays(-2));
        return close.Count == 1 ? close[0] : close.MaxBy(ByHeader)!;
    }

    /// <summary>The file placed by the time in its header, or by its name when that can't be read.</summary>
    private JournalFile ByHeader(JournalFile file) => HeaderTime(file) is { } when ? file with { WhenUtc = when } : file;

    private DateTime? HeaderTime(JournalFile file)
    {
        if (_headers.TryGetValue(file.Name, out var known)) return known;

        var buffer = new byte[4096];
        int count;
        try
        {
            using var fs = OpenJournal(file.Path);
            count = fs.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }   // asked again next tick

        var end = buffer.AsSpan(0, count).IndexOf((byte)'\n');
        if (end < 0 && count < buffer.Length) return null;   // still being written
        DateTime? when = end >= 0
            && JournalEntry.TryParse(Encoding.UTF8.GetString(buffer, 0, end).TrimStart('\uFEFF'), historical: true, out var e)
            && e.Event == "Fileheader" && e.Timestamp != default ? e.Timestamp.UtcDateTime : null;
        return _headers[file.Name] = when;
    }

    /// <summary>Chooses the starting point: the newest file, with everything on disk now counted as history.</summary>
    private void Begin(List<JournalFile> files)
    {
        _started = true;
        _current = null;
        _handled.Clear();
        foreach (var file in files) _handled.Add(file.Name);
        if (files.Count == 0) return;
        var newest = NewestOf(files);
        MoveTo(newest);
        _oldMode = _replayRequested ? ReadMode.History : ReadMode.Skip;
        _oldBytes = LengthOf(newest.Path);
    }

    /// <summary>
    /// The current length of a journal file. Not taken from the folder listing, which on Windows can lag
    /// behind a file that is being written.
    /// </summary>
    private long LengthOf(string path)
    {
        try
        {
            using var fs = OpenJournal(path);
            return fs.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* locked: ask for the length alone */ }

        try { return new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return long.MaxValue;   // unknown: ReadNewLines settles for the length when it first opens the file
        }
    }

    private void MoveTo(JournalFile file)
    {
        _handled.Add(file.Name);
        _current = file;
        _position = 0;
        _oldBytes = 0;
        _oldMode = ReadMode.Live;
        _failedReads = 0;
        _tailWaits = 0;
        _tailEnd = 0;
    }

    /// <summary>Reads on in the current file. The watcher may move on from it when the result is CaughtUp.</summary>
    private Progress ReadCurrent(List<JournalFile> files, bool newerWaits, CancellationToken ct)
    {
        var file = _current!;
        var before = _position;
        long tail;
        try { tail = ReadNewLines(file.Path, ct); }
        catch (Exception ex)
        {
            var missing = ex is FileNotFoundException or DirectoryNotFoundException;
            if (missing && !newerWaits)   // it may come back; nothing depends on it yet
                return files.Exists(file.SameFile) ? Progress.Unreadable : Progress.CaughtUp;

            if (ex is IOException or UnauthorizedAccessException) LibraryFaults.Report("Journal: read", ex);
            else ReportError(ex);
            if (!newerWaits) return Progress.Unreadable;

            if (missing && !files.Exists(file.SameFile))
            {
                GiveUp(new FileNotFoundException($"{file.Name} is gone; anything not read from it yet is lost.", ex));
                return Progress.CaughtUp;
            }
            if (_position != before) _failedReads = 0;
            if (++_failedReads < MaxFailedReads) return Progress.Backlog;
            GiveUp(new IOException($"{file.Name} could not be read; everything after byte {_position} is skipped.", ex));
            return Progress.CaughtUp;
        }

        if (ct.IsCancellationRequested) return Progress.Backlog;
        _failedReads = 0;
        if (tail == 0 || !newerWaits) return Progress.CaughtUp;

        // Something is still writing the last line, or never will again.
        if (_position + tail != _tailEnd) _tailWaits = 0;
        _tailEnd = _position + tail;
        if (++_tailWaits < MaxTailWaits) return Progress.Backlog;
        GiveUp(new EndOfStreamException($"{file.Name} ends in the middle of a line; its last {tail} bytes are skipped."));
        return Progress.CaughtUp;
    }

    /// <summary>
    /// Announces that journal data is lost. Not through <see cref="ReportError"/>, which would drop a second
    /// file given up for the same reason within a minute.
    /// </summary>
    private void GiveUp(Exception ex)
    {
        LibraryFaults.Report("Journal: give up on a file", ex);
        try { Error?.Invoke(ex); }
        catch { /* a faulty logger must not kill the watcher */ }
    }

    /// <summary>
    /// Publishes every complete line from <see cref="_position"/> to the end of the file and advances
    /// <see cref="_position"/> past each. The position comes from the same stream the lines were read
    /// from (never a separate length query), so lines appended while reading are picked up next tick
    /// rather than skipped, and a half-written last line is left unconsumed until it is finished.
    /// A line that was still being written when watching started is live: its event is only known now.
    /// </summary>
    /// <returns>The length of that half-written line in bytes, or 0 when everything has been consumed.</returns>
    private long ReadNewLines(string path, CancellationToken ct)
    {
        using var fs = OpenJournal(path);

        // Defensive: if the file shrank (shouldn't happen for a journal), restart from 0 — but
        // what's re-read is history we have already seen, so it must not replay as live events.
        var length = fs.Length;
        if (length < _position) { _position = 0; _oldMode = ReadMode.History; _oldBytes = length; }
        _oldBytes = Math.Min(_oldBytes, length);
        if (length == _position) return 0;

        var chunkStart = _position;
        fs.Seek(chunkStart, SeekOrigin.Begin);

        var chunk = new byte[64 * 1024];
        using var line = new MemoryStream();
        int read;
        while ((read = fs.Read(chunk, 0, chunk.Length)) > 0)
        {
            var from = 0;
            for (var i = 0; i < read; i++)
            {
                if (chunk[i] != (byte)'\n') continue;
                if (ct.IsCancellationRequested) return 0;
                line.Write(chunk, from, i - from);
                var mode = ModeOf(line, chunkStart + i);
                if (_replaying && mode == ReadMode.Live) return 0;
                from = i + 1;
                // Before publishing: whatever happens next, this line must not be published again.
                _position = chunkStart + from;
                if (mode != ReadMode.Skip && !EmitLine(line, mode) && line.Length > 2)
                    LibraryFaults.ReportBadData("Journal: read", $"a {line.Length}-byte line is not a journal event");
                line.SetLength(0);
            }
            line.Write(chunk, from, read - from);
            chunkStart += read;
        }

        // Whatever follows the last newline is either a line still being written (leave it for
        // the next tick) or a complete final line the game didn't terminate. A truncated JSON
        // object never parses, so "parses" is a safe test for "complete".
        if (line.Length > 0)
        {
            var mode = ModeOf(line, chunkStart);
            if (_replaying && mode == ReadMode.Live) return line.Length;
            if (IsBlank(line) || (EndsWithBrace(line) && EmitLine(line, mode))) _position = chunkStart;
            else if (line.Length > MaxUnterminatedTailBytes)
            {
                _position = chunkStart;
                LibraryFaults.ReportBadData("Journal: read", $"skipped {line.Length} bytes without a line end");
            }
        }

        return chunkStart - _position;
    }

    /// <summary>
    /// How to treat a line of the current file that ends (before its newline) at <paramref name="end"/>. A line
    /// that was complete at the start but for its line end is an old one.
    /// </summary>
    private ReadMode ModeOf(MemoryStream line, long end)
    {
        if (line.Length > 0 && line.GetBuffer()[line.Length - 1] == (byte)'\r') end--;
        return end <= _oldBytes ? _oldMode : ReadMode.Live;
    }

    private static bool IsBlank(MemoryStream line)
        => line.GetBuffer().AsSpan(0, (int)line.Length).IndexOfAnyExcept((byte)'\r', (byte)' ', (byte)'\t') < 0;

    /// <summary>Cheap pre-check that an unterminated tail could be a finished JSON object, to avoid parsing every tick.</summary>
    private static bool EndsWithBrace(MemoryStream line)
    {
        var buf = line.GetBuffer();
        for (var i = (int)line.Length - 1; i >= 0; i--)
        {
            var b = buf[i];
            if (b is (byte)'\r' or (byte)' ' or (byte)'\t') continue;
            return b == (byte)'}';
        }
        return false;
    }

    /// <summary>Decodes and, unless skipping, publishes one line. Returns true when it was a well-formed journal entry.</summary>
    private bool EmitLine(MemoryStream line, ReadMode mode)
    {
        JournalEntry e;
        try
        {
            var text = Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length)
                .TrimEnd('\r', '\n').TrimStart('﻿');
            if (!JournalEntry.TryParse(text, mode == ReadMode.History, out e)) return false;
        }
        catch (Exception ex)
        {
            // One bad line must never stop the pump.
            ReportError(ex);
            return false;
        }

        if (mode == ReadMode.Skip) return true;

        // The line parsed, so it counts as consumed even if an observer of the bus throws: an
        // unterminated tail that stayed "unconsumed" would be re-read and re-published every tick.
        try { _bus.Publish(e); }
        catch (Exception ex) { ReportError(ex); }
        return true;
    }

    private void EmitStatusFileSafe(string name, bool historical)
    {
        try { EmitStatusFile(name, historical); }
        catch (Exception ex) { ReportError(ex); }
    }

    /// <summary>
    /// Records which write of a sidecar file is on disk, without reading it. One first noted by Replay stays
    /// historical whenever it is published. Null when there is no such file.
    /// </summary>
    private StatusFileState? NoteStatusFile(string name, bool historical)
    {
        (DateTime, long) stamp;
        try
        {
            var info = new FileInfo(Path.Combine(_dir, name));
            if (!info.Exists) return null;
            stamp = (info.LastWriteTimeUtc, info.Length);
        }
        catch (Exception ex) { LibraryFaults.Report("Journal: read status file", ex); return null; }

        if (!_statusStates.TryGetValue(name, out var state))
            _statusStates[name] = state = new StatusFileState { Stamp = default };

        if (state.Stamp != stamp)
        {
            // A new write of the file: start afresh.
            state.Stamp = stamp;
            state.Done = false;
            state.Attempts = 0;
            state.Historical = historical;
        }
        return state;
    }

    private void EmitStatusFile(string name, bool historical)
    {
        if (NoteStatusFile(name, historical) is not { } state) return;
        if (state.Done || state.Attempts >= MaxStatusAttempts) return;

        // The stamp counts as handled only once the content has been parsed and published. A read that
        // lands mid-rewrite (empty, partial, locked) is retried on the next ticks, bounded so a file
        // that is genuinely unparseable isn't re-read forever.
        state.Attempts++;
        string content;
        try { content = ReadAllTextShared(Path.Combine(_dir, name)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LibraryFaults.Report("Journal: read status file", ex); return; }
        if (string.IsNullOrWhiteSpace(content)) return;

        if (!JournalEntry.TryParse(content, state.Historical, out var e))
        {
            if (state.Attempts == MaxStatusAttempts)
                LibraryFaults.ReportBadData("Journal: read status file", $"{name} is not a journal event");
            return;
        }
        state.Done = true;
        _bus.Publish(e);
    }

    /// <summary>The journal files in the folder, or null when it can't be listed.</summary>
    private List<JournalFile>? ListJournals()
    {
        try { return ListFiles(_dir); }
        catch (Exception ex) { LibraryFaults.Report("Journal: list the folder", ex); return null; }
    }

    /// <summary>The journal files in a folder, oldest first by <see cref="SortKey"/>. Throws when it can't be listed.</summary>
    internal static List<JournalFile> ListFiles(string dir)
    {
        var files = new List<JournalFile>();
        foreach (var file in new DirectoryInfo(dir).GetFiles("Journal.*.log"))
        {
            var (when, part, gameNamed) = SortKey(file.Name, file.LastWriteTimeUtc);
            files.Add(new JournalFile(file.FullName, file.Name, when, part, gameNamed));
        }
        files.Sort();
        return files;
    }

    // Journal.2026-10-06T123456.01.log (current) or Journal.261006123456.01.log (legacy):
    // the game's local start time of the session, then a part number for the same-second rollover.
    [GeneratedRegex(@"^Journal\.(?:(?<y4>\d{4})-(?<mo4>\d{2})-(?<d4>\d{2})T(?<h4>\d{2})(?<mi4>\d{2})(?<s4>\d{2})|(?<y2>\d{2})(?<mo2>\d{2})(?<d2>\d{2})(?<h2>\d{2})(?<mi2>\d{2})(?<s2>\d{2}))(?:\.(?<part>\d+))?\.log$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex JournalNameRegex();

    /// <summary>
    /// Chronological ordering key for a journal file: the session start embedded in its name (which a
    /// backup, sync or antivirus touch can't change), falling back to the last-write time for a name
    /// that doesn't follow the game's pattern.
    /// </summary>
    internal static (DateTime WhenUtc, int Part, bool GameNamed) SortKey(string fileName, DateTime lastWriteUtc)
    {
        var m = JournalNameRegex().Match(fileName);
        if (m.Success)
        {
            var modern = m.Groups["y4"].Success;
            string Get(string modernName, string legacyName) => m.Groups[modern ? modernName : legacyName].Value;
            var year = modern ? int.Parse(Get("y4", "y2"), CultureInfo.InvariantCulture)
                              : 2000 + int.Parse(Get("y4", "y2"), CultureInfo.InvariantCulture);
            try
            {
                var local = new DateTime(
                    year,
                    int.Parse(Get("mo4", "mo2"), CultureInfo.InvariantCulture),
                    int.Parse(Get("d4", "d2"), CultureInfo.InvariantCulture),
                    int.Parse(Get("h4", "h2"), CultureInfo.InvariantCulture),
                    int.Parse(Get("mi4", "mi2"), CultureInfo.InvariantCulture),
                    int.Parse(Get("s4", "s2"), CultureInfo.InvariantCulture),
                    DateTimeKind.Local);
                var part = m.Groups["part"].Success
                    && int.TryParse(m.Groups["part"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p : 0;
                return (local.ToUniversalTime(), part, true);
            }
            catch (ArgumentOutOfRangeException) { /* an impossible date: fall through to the mtime */ }
        }
        return (lastWriteUtc, 0, false);
    }

    private static string ReadAllTextShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
