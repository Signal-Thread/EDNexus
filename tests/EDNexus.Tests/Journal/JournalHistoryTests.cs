using EDNexus.Core.Journal;
using Xunit;

namespace EDNexus.Tests.Journal;

public sealed class JournalHistoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ednexus-history-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Write(string name, string text = "") => File.WriteAllText(Path.Combine(_dir, name), text);

    private string[] Names(DateTimeOffset? from = null) => JournalHistory.Files(_dir, from).Select(f => Path.GetFileName(f)!).ToArray();

    [Fact]
    public void Lists_both_name_formats_oldest_first()
    {
        Write("Journal.2026-10-06T120000.01.log");
        Write("Journal.2026-10-06T120000.02.log");
        Write("Journal.200101120000.01.log");
        Write("Status.json");

        Assert.Equal(["Journal.200101120000.01.log", "Journal.2026-10-06T120000.01.log", "Journal.2026-10-06T120000.02.log"], Names());
    }

    [Fact]
    public void Starts_with_the_session_the_moment_falls_in()
    {
        Write("Journal.2026-10-01T120000.01.log");
        Write("Journal.2026-10-05T120000.01.log");
        Write("Journal.2026-10-09T120000.01.log");

        Assert.Equal(["Journal.2026-10-05T120000.01.log", "Journal.2026-10-09T120000.01.log"],
            Names(new DateTimeOffset(2026, 10, 7, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal(3, Names(DateTimeOffset.UnixEpoch).Length);
    }

    [Fact]
    public void A_folder_or_file_that_is_not_there_gives_nothing_instead_of_throwing()
    {
        Assert.Empty(JournalHistory.Files(Path.Combine(_dir, "missing")));
        Assert.Empty(JournalHistory.Lines(Path.Combine(_dir, "missing.log")));
    }

    [Fact]
    public void Reads_a_file_the_game_still_has_open()
    {
        var path = Path.Combine(_dir, "Journal.2026-10-06T120000.01.log");
        using var game = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        game.Write("a\nb\n"u8);
        game.Flush();

        Assert.Equal(["a", "b"], JournalHistory.Lines(path));
    }
}
