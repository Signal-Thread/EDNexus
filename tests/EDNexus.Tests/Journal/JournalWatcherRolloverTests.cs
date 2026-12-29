using System.Text;
using SignalThread.Elite.Journal;
using Xunit;

namespace EDNexus.Tests.Journal;

/// <summary>
/// No journal line is lost or published twice when the game moves on to another file, or a file can't be
/// read for a while (#482). Every test drives the watcher's ticks itself, so none depends on timing.
/// </summary>
public class JournalWatcherRolloverTests : IDisposable
{
    private const string A = "Journal.2026-08-01T100000.01.log";
    private const string B = "Journal.2026-08-01T110000.01.log";
    private const string C = "Journal.2026-08-01T120000.01.log";

    /// <summary>More ticks than the watcher spends on a file before giving up on it.</summary>
    private const int ManyTicks = 500;

    private readonly string _dir = Directory.CreateTempSubdirectory("ednexus-rollover-").FullName;
    private readonly JournalEventBus _bus = new();
    private readonly List<JournalEntry> _seen = new();
    private readonly List<Exception> _errors = new();
    private readonly JournalWatcher _watcher;

    /// <summary>Files that fail, and the byte each fails at (0: it can't even be opened).</summary>
    private readonly Dictionary<string, long> _failAt = new();

    /// <summary>What the game does while a file is being read: runs once, before the first byte is returned.</summary>
    private Action? _duringRead;

    private int _completed;   // PollCompleted raised so far

    public JournalWatcherRolloverTests()
    {
        _bus.SubscribeAny(_seen.Add);
        _watcher = NewWatcher();
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private JournalWatcher NewWatcher(TimeSpan? interval = null)
    {
        var watcher = new JournalWatcher(_dir, _bus, interval);
        watcher.Error += _errors.Add;
        watcher.PollCompleted += () => _completed++;
        var open = watcher.OpenJournal;
        watcher.OpenJournal = path =>
        {
            if (!_failAt.TryGetValue(Path.GetFileName(path), out var at)) at = long.MaxValue;
            return at == 0 ? throw new IOException("locked") : new TestStream(open(path), at, OnRead);
        };
        return watcher;
    }

    private void OnRead()
    {
        var action = _duringRead;
        _duringRead = null;
        action?.Invoke();
    }

    private string PathOf(string name) => Path.Combine(_dir, name);

    private static string Line(string ev) => $$"""{"timestamp":"2026-08-01T10:00:00Z","event":"{{ev}}"}""" + "\n";

    private static string Lines(params string[] events) => string.Concat(events.Select(Line));

    private void Append(string name, string raw) => File.AppendAllText(PathOf(name), raw, new UTF8Encoding(false));

    private void Poll(int times = 1)
    {
        for (var i = 0; i < times; i++) _watcher.PollOnce();
    }

    private void AssertSeen(params string[] events) => Assert.Equal(events, _seen.Select(e => e.Event));

    private void AssertLive(params string[] events) =>
        Assert.Equal(events, _seen.Where(e => !e.IsHistorical).Select(e => e.Event));

    /// <summary>Rewrites Cargo.json, with a different length for each count so that its stamp changes too.</summary>
    private void WriteCargo(int count) =>
        File.WriteAllText(PathOf("Cargo.json"), $$"""{"event":"Cargo","Count":{{count}}}""" + new string(' ', count));

    /// <summary>
    /// Calls back before each read, and reads normally up to a byte offset, where it fails like a disk or network
    /// share that went away.
    /// </summary>
    private sealed class TestStream(Stream inner, long failAt, Action onRead) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override int Read(byte[] buffer, int offset, int count)
        {
            onRead();
            var left = failAt - inner.Position;
            if (left <= 0) throw new IOException("read error");
            return inner.Read(buffer, offset, (int)Math.Min(count, left));
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    // --- Several files between two polls. ---

    [Fact]
    public void Every_file_created_between_two_polls_is_read_in_order()
    {
        Append(A, Lines("A1"));
        _watcher.Replay();

        Append(C, Lines("C1", "C2"));   // written to disk out of order: the names decide
        Append(B, Lines("B1", "B2"));
        Append(A, Lines("A2"));
        Poll(3);

        AssertSeen("A1", "A2", "B1", "B2", "C1", "C2");
        AssertLive("A2", "B1", "B2", "C1", "C2");
        Assert.Empty(_errors);
    }

    [Fact]
    public void Both_name_formats_and_part_numbers_are_read_in_order()
    {
        string[] names =
        [
            "Journal.260801110000.01.log",
            "Journal.260801110000.02.log",
            "Journal.2026-08-01T113000.01.log",
            "Journal.2026-08-01T113000.02.log",
            "Journal.2026-08-01T113000.10.log",
            "Journal.260801120000.01.log",
        ];
        Append(A, Lines("A1"));
        _watcher.Replay();

        for (var i = names.Length - 1; i >= 0; i--) Append(names[i], Lines("E" + i));
        Poll(2);

        AssertSeen("A1", "E0", "E1", "E2", "E3", "E4", "E5");
    }

    [Fact]
    public void Files_created_between_the_replay_and_the_first_poll_are_live()
    {
        Append(A, Lines("A1"));
        _watcher.Replay();
        Append(B, Lines("B1"));
        Append(C, Lines("C1"));

        Poll();

        AssertLive("B1", "C1");
        AssertSeen("A1", "B1", "C1");
    }

    [Fact]
    public async Task The_first_file_created_after_a_replay_of_an_empty_folder_is_live()
    {
        var watcher = NewWatcher();
        watcher.Replay();
        Append(A, Lines("A1"));
        using var stop = new CancellationTokenSource();
        watcher.PollCompleted += stop.Cancel;

        await watcher.RunAsync(stop.Token);

        AssertLive("A1");
    }

    // --- The local time in a name can go back while time goes on. ---

    // The clocks go back at 06:00Z: 01:50 daylight time is followed by 01:10 standard time.
    private const string BeforeChange = "Journal.2026-11-01T015000.01.log";
    private const string AfterChange = "Journal.2026-11-01T011000.01.log";

    private static string Header(string utc) => $$"""{"timestamp":"{{utc}}","event":"Fileheader","part":1}""" + "\n";

    [Fact]
    public void A_session_started_after_the_clocks_went_back_is_followed()
    {
        Append(BeforeChange, Header("2026-11-01T05:50:00Z"));
        _watcher.Replay();

        Append(AfterChange, Header("2026-11-01T06:10:00Z")[..30]);   // not to be judged by its name for good
        Poll();
        Append(AfterChange, Header("2026-11-01T06:10:00Z")[30..] + Lines("New"));
        Poll(2);

        AssertLive("Fileheader", "New");
        Assert.Empty(_errors);
    }

    [Fact]
    public void The_session_started_after_the_clocks_went_back_is_the_newest_at_startup()
    {
        Append(BeforeChange, Header("2026-11-01T05:50:00Z") + Lines("Old"));
        Append(AfterChange, Header("2026-11-01T06:10:00Z") + Lines("New"));

        _watcher.Replay();

        AssertSeen("Fileheader", "New");
    }

    [Fact]
    public void An_old_journal_put_back_while_watching_is_not_published()
    {
        Append(B, Header("2026-08-01T11:00:00Z"));
        _watcher.Replay();

        Append(A, Header("2026-08-01T10:00:00Z") + Lines("A1"));
        Poll(2);

        AssertSeen("Fileheader");
    }

    [Theory]
    [InlineData("Journal.2026-08-01T100000.01 - Copy.log")]
    [InlineData("Journal.backup.log")]
    public void A_copy_made_while_watching_is_not_published(string copy)
    {
        Append(A, Header("2026-08-01T10:00:00Z") + Lines("A1"));
        _watcher.Replay();

        File.Copy(PathOf(A), PathOf(copy));
        File.SetLastWriteTimeUtc(PathOf(copy), new DateTime(2040, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Poll(2);
        Append(A, Lines("A2"));
        Poll();

        AssertSeen("Fileheader", "A1", "A2");
    }

    [Fact]
    public void A_copy_of_the_newest_journal_at_startup_does_not_take_its_place()
    {
        const string copy = "Journal.2026-08-01T100000.01 - Copy.log";
        Append(A, Header("2026-08-01T10:00:00Z") + Lines("A1"));
        File.Copy(PathOf(A), PathOf(copy));
        File.SetLastWriteTimeUtc(PathOf(copy), new DateTime(2040, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        _watcher.Replay();

        Append(A, Lines("A2"));
        Poll();

        AssertLive("A2");
    }

    // --- What was there at startup stays history. ---

    [Fact]
    public void Older_journals_on_disk_at_startup_are_never_published()
    {
        Append(A, Lines("A1"));
        Append(B, Lines("B1"));
        Append(C, Lines("C1"));
        _watcher.Replay();

        Append(A, Lines("A2"));
        File.Delete(PathOf(C));   // the older ones must not take over from it
        Poll(3);

        AssertSeen("C1");
        Assert.True(_seen[0].IsHistorical);
    }

    [Fact]
    public void An_oddly_named_old_file_is_not_published_when_something_touches_it()
    {
        Append("Journal.backup.log", Lines("Old"));
        File.SetLastWriteTimeUtc(PathOf("Journal.backup.log"), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Append(A, Lines("A1"));
        _watcher.Replay();

        File.SetLastWriteTimeUtc(PathOf("Journal.backup.log"), new DateTime(2040, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Poll(2);

        AssertSeen("A1");
    }

    [Fact]
    public async Task Without_a_replay_watching_starts_at_the_end_of_the_newest_file()
    {
        Append(A, Lines("A1"));
        Append(B, Lines("B1") + Line("B2")[..20]);   // the game is in the middle of a line
        var watcher = NewWatcher();
        using var stop = new CancellationTokenSource();
        var polls = 0;
        watcher.PollCompleted += () =>
        {
            if (++polls == 1) { Append(B, Line("B2")[20..]); Append(C, Lines("C1")); }
            else stop.Cancel();
        };

        await watcher.RunAsync(stop.Token);

        AssertLive("B2", "C1");
        AssertSeen("B2", "C1");
    }

    [Fact]
    public void Without_a_replay_a_file_that_cant_be_read_at_first_is_not_published_from_its_start()
    {
        Append(A, Lines("A1", "A2"));
        _failAt[A] = 0;
        Poll();
        _failAt.Clear();
        Poll();
        Append(A, Lines("A3"));
        Poll();

        AssertSeen("A3");
    }

    // --- What was written after the start is live, however late it is read. ---

    [Fact]
    public void Without_a_replay_a_line_written_during_the_first_read_is_published()
    {
        Append(A, Lines("A1"));
        _duringRead = () => Append(A, Lines("A2"));

        Poll(2);

        AssertSeen("A2");
        AssertLive("A2");
    }

    [Fact]
    public void A_line_written_during_the_replay_is_left_for_the_first_poll_to_publish_live()
    {
        Append(A, Lines("A1"));
        _duringRead = () => Append(A, Lines("A2"));

        _watcher.Replay();
        AssertSeen("A1");
        Assert.True(_seen[0].IsHistorical);

        Poll(2);
        AssertSeen("A1", "A2");
        AssertLive("A2");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Lines_written_while_the_first_file_is_locked_are_live(bool replay)
    {
        Append(A, Lines("A1") + Line("A2")[..20]);   // the game is in the middle of a line
        _failAt[A] = 0;
        if (replay) _watcher.Replay();
        Poll();
        Append(A, Line("A2")[20..] + Lines("A3"));
        Poll();

        _failAt.Clear();
        Poll(2);

        AssertSeen(replay ? ["A1", "A2", "A3"] : ["A2", "A3"]);
        AssertLive("A2", "A3");
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void A_line_that_only_lacked_its_line_end_at_the_start_is_not_live(string lineEnd)
    {
        Append(A, Lines("A1") + Line("A2").TrimEnd());
        _failAt[A] = 0;
        Poll();
        Append(A, lineEnd + Lines("A3"));
        _failAt.Clear();
        Poll(2);

        AssertSeen("A3");
    }

    [Fact]
    public void A_replay_that_fails_half_way_does_not_make_later_lines_history()
    {
        Append(A, Lines("A1", "A2"));
        _failAt[A] = Lines("A1").Length + 10;
        _watcher.Replay();
        Append(A, Lines("A3"));
        Poll();

        _failAt.Clear();
        Poll(2);

        AssertSeen("A1", "A2", "A3");
        AssertLive("A3");
    }

    // --- Status files wait for the journal. ---

    [Fact]
    public void Status_files_wait_while_an_older_file_cant_be_read()
    {
        Append(A, Lines("A1"));
        WriteCargo(1);
        _watcher.Replay();
        _seen.Clear();
        Append(A, Lines("A2"));
        Append(B, Lines("B1"));
        WriteCargo(2);
        _failAt[A] = 0;

        Poll(3);
        Assert.Empty(_seen);
        Assert.Equal(0, _completed);

        _failAt.Clear();
        Poll(2);
        AssertLive("A2", "B1", "Cargo");
        Assert.Equal(2, _seen[^1].GetInt64("Count"));
        Assert.Equal(2, _completed);
    }

    [Fact]
    public void Status_files_wait_for_the_end_of_a_half_written_line_in_an_older_file()
    {
        Append(A, Lines("A1"));
        _watcher.Replay();
        Append(A, Line("A2")[..20]);
        Append(B, Lines("B1"));
        WriteCargo(2);

        Poll();
        AssertSeen("A1");
        Assert.Equal(0, _completed);

        Append(A, Line("A2")[20..]);
        Poll();
        AssertSeen("A1", "A2", "B1", "Cargo");
        Assert.Equal(1, _completed);
    }

    [Fact]
    public void Status_files_follow_the_newer_journal_once_an_older_one_is_given_up()
    {
        Append(A, Lines("A1"));
        _watcher.Replay();
        Append(A, Lines("A2"));
        Append(B, Lines("B1"));
        WriteCargo(2);
        _failAt[A] = 0;

        Poll(ManyTicks);

        AssertSeen("A1", "B1", "Cargo");
        Assert.Single(_errors);
        Assert.InRange(_completed, 1, ManyTicks - 1);
    }

    [Fact]
    public void Status_files_wait_for_a_new_journal_that_cant_be_opened_yet()
    {
        Append(A, Lines("A1"));
        _watcher.Replay();
        Append(B, Lines("B1"));
        WriteCargo(2);
        _failAt[B] = 0;

        Poll(3);
        AssertSeen("A1");
        Assert.Equal(0, _completed);

        _failAt.Clear();
        Poll();
        AssertSeen("A1", "B1", "Cargo");
        Assert.Equal(1, _completed);
    }

    [Fact]
    public void Status_files_do_not_wait_for_ever_for_the_newest_journal()
    {
        Append(A, Lines("A1"));
        _watcher.Replay();
        WriteCargo(2);
        _failAt[A] = 0;

        Poll(ManyTicks);   // nothing newer will ever end the wait

        AssertSeen("A1", "Cargo");
        Assert.InRange(_completed, 1, ManyTicks - 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Status_files_of_a_replay_cut_short_follow_its_journal_and_are_history_unless_rewritten(bool rewritten)
    {
        Append(A, Lines("A1", "A2"));
        WriteCargo(1);
        _failAt[A] = Lines("A1").Length + 10;
        _watcher.Replay();
        AssertSeen("A1");

        if (rewritten) WriteCargo(2);
        Poll();
        _failAt.Clear();
        Poll(2);

        AssertSeen("A1", "A2", "Cargo");
        Assert.Equal(!rewritten, _seen[^1].IsHistorical);
    }

    [Fact]
    public void A_folder_that_cant_be_listed_during_the_replay_is_replayed_as_history_later()
    {
        Directory.Delete(_dir);
        _watcher.Replay();
        Poll();

        Directory.CreateDirectory(_dir);
        Append(A, Lines("A1"));
        Append(B, Lines("B1"));
        Poll();
        Append(B, Lines("B2"));
        Poll();

        AssertSeen("B1", "B2");
        AssertLive("B2");
    }

    // --- Read failures. ---

    [Fact]
    public void A_previous_file_that_cant_be_read_is_finished_before_moving_on()
    {
        Append(A, Lines("A1"));
        _watcher.Replay();
        Append(A, Lines("A2", "A3"));
        Append(B, Lines("B1"));

        _failAt[A] = 0;
        Poll(3);
        AssertSeen("A1");

        _failAt.Clear();
        Poll(2);
        AssertSeen("A1", "A2", "A3", "B1");
        AssertLive("A2", "A3", "B1");
        Assert.Empty(_errors);
    }

    [Fact]
    public void A_locked_previous_file_is_finished_once_the_lock_goes()
    {
        Append(A, Lines("A1"));
        _watcher.Replay();
        Append(A, Lines("A2"));
        Append(B, Lines("B1"));

        using (new FileStream(PathOf(A), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Poll();
        Poll();

        AssertSeen("A1", "A2", "B1");
    }

    [Fact]
    public void A_failure_in_the_middle_of_a_file_repeats_and_loses_nothing()
    {
        Append(A, Lines("A1"));
        _watcher.Replay();
        Append(A, Lines("A2", "A3", "A4"));
        Append(B, Lines("B1", "B2"));
        Append(C, Lines("C1"));

        _failAt[A] = Lines("A1", "A2").Length + 10;   // inside A3
        Poll(3);
        AssertSeen("A1", "A2");

        _failAt.Clear();
        _failAt[B] = Lines("B1").Length + 10;         // and then inside B2
        Poll(3);
        AssertSeen("A1", "A2", "A3", "A4", "B1");

        _failAt.Clear();
        Poll(2);
        AssertSeen("A1", "A2", "A3", "A4", "B1", "B2", "C1");
        Assert.All(_seen.Skip(1), e => Assert.False(e.IsHistorical));
    }

    [Fact]
    public void A_failure_in_the_middle_of_the_newest_file_repeats_nothing()
    {
        _watcher.Replay();
        Append(A, Lines("A1", "A2"));
        _failAt[A] = Lines("A1").Length + 10;
        Poll(ManyTicks);   // nothing newer is waiting, so it is never given up
        AssertSeen("A1");

        _failAt.Clear();
        Poll(2);
        AssertSeen("A1", "A2");
    }

    [Fact]
    public void A_replay_that_fails_half_way_continues_as_history_then_goes_live()
    {
        Append(A, Lines("A1", "A2"));
        _failAt[A] = Lines("A1").Length + 10;
        _watcher.Replay();
        Append(B, Lines("B1"));
        Poll(2);
        AssertSeen("A1");

        _failAt.Clear();
        Poll();
        AssertSeen("A1", "A2", "B1");
        AssertLive("B1");
    }

    [Fact]
    public void A_file_that_stays_unreadable_is_given_up_after_a_while_and_reported()
    {
        Append(A, Lines("A1"));
        _watcher.Replay();
        Append(A, Lines("A2"));
        Append(B, Lines("B1"));
        Append(C, Lines("C1"));
        _failAt[A] = 0;
        _failAt[B] = 0;

        Poll(ManyTicks);

        AssertSeen("A1", "C1");
        Assert.Collection(_errors,   // one each, although they are alike and close together
            e => Assert.Contains(A, e.Message),
            e => Assert.Contains(B, e.Message));
        Assert.All(_errors, e => Assert.DoesNotContain(_dir, e.Message));

        _failAt.Clear();
        Poll(2);
        AssertSeen("A1", "C1");      // never published out of order
    }

    [Fact]
    public void A_deleted_file_does_not_hold_up_the_next_one()
    {
        Append(A, Lines("A1"));
        _watcher.Replay();
        File.Delete(PathOf(A));
        Append(B, Lines("B1"));

        Poll();

        AssertSeen("A1", "B1");
        AssertLive("B1");
        Assert.Contains(A, Assert.Single(_errors).Message);
    }

    // --- Lines without a newline at the end of an older file. ---

    [Fact]
    public void A_half_written_line_in_the_previous_file_may_still_be_finished()
    {
        Append(A, Lines("A1"));
        _watcher.Replay();
        Append(A, Line("A2")[..20]);
        Append(B, Lines("B1"));
        Poll();
        AssertSeen("A1");

        Append(A, Line("A2")[20..]);
        Poll();

        AssertSeen("A1", "A2", "B1");
        Assert.Empty(_errors);
    }

    [Fact]
    public void A_line_the_game_never_finished_is_dropped_soon_and_reported()
    {
        Append(A, Lines("A1") + Line("A2")[..20]);   // the game crashed
        _watcher.Replay();
        Append(B, Lines("B1"));

        Poll(10);

        AssertSeen("A1", "B1");
        Assert.Contains(A, Assert.Single(_errors).Message);
    }

    [Fact]
    public void A_complete_last_line_without_a_newline_does_not_hold_up_the_next_file()
    {
        Append(A, Lines("A1"));
        _watcher.Replay();
        Append(A, Line("A2").TrimEnd());
        Append(B, Lines("B1"));

        Poll();

        AssertSeen("A1", "A2", "B1");
        Assert.Empty(_errors);
    }

    [Fact]
    public void A_multi_byte_character_cut_by_a_read_failure_is_not_corrupted()
    {
        const string json = """{"timestamp":"2026-08-01T10:00:00Z","event":"Docked","StationName":"Café ☕"}""";
        Append(A, Lines("A1"));
        _watcher.Replay();
        Append(A, json + "\n");
        Append(B, Lines("B1"));
        _failAt[A] = Array.IndexOf(File.ReadAllBytes(PathOf(A)), (byte)0xC3) + 1;
        Poll();
        _failAt.Clear();
        Poll();

        AssertSeen("A1", "Docked", "B1");
        Assert.Equal("Café ☕", _seen[1].GetString("StationName"));
    }

    // --- Cancellation. ---

    [Fact]
    public async Task Cancelling_stops_between_lines_and_a_later_run_continues_there()
    {
        Append(A, Lines("A1"));
        var watcher = NewWatcher();
        watcher.Replay();
        Append(A, Lines("A2", "A3"));
        Append(B, Lines("B1"));
        using var first = new CancellationTokenSource();
        _bus.Subscribe("A2", _ => first.Cancel());

        await watcher.RunAsync(first.Token);
        AssertSeen("A1", "A2");

        using var second = new CancellationTokenSource();
        watcher.PollCompleted += second.Cancel;
        await watcher.RunAsync(second.Token);
        AssertSeen("A1", "A2", "A3", "B1");
    }
}
