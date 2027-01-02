using EDNexus.Core.Journal;
using Xunit;

namespace EDNexus.Tests;

public class LegacyJournalFolderTests
{
    [Theory]
    [InlineData("/old", null, "/old")]   // set up before the rename: still works
    [InlineData("/old", " ", "/old")]
    [InlineData("/old", "/new", "/new")] // the new name wins
    [InlineData(null, "/new", "/new")]
    [InlineData(" ", null, null)]
    [InlineData(null, null, null)]
    public void The_old_variable_counts_only_while_the_new_one_is_not_set(string? old, string? current, string? expected)
    {
        var env = new Dictionary<string, string?> { ["EDNEXUS_JOURNAL_DIR"] = old, ["ELITE_JOURNAL_DIR"] = current };

        LegacyJournalFolder.Apply(env.GetValueOrDefault, (name, value) => env[name] = value);

        Assert.Equal(expected, env["ELITE_JOURNAL_DIR"]);
    }
}
