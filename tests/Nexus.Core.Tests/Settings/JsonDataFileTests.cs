using System.Text.Json;
using Nexus.Core.Settings;
using Nexus.Core.Telemetry;
using Xunit;

namespace Nexus.Core.Tests.Settings;

public sealed class JsonDataFileTests : IDisposable
{
    private sealed class Doc { public int Value { get; set; } }

    private readonly string _root = Directory.CreateTempSubdirectory("nexus-data-").FullName;
    private readonly string _what = "Test data " + Guid.NewGuid().ToString("N");

    private string FilePath => Path.Combine(_root, "sub", "data.json");
    private JsonDataFile<Doc> File_(Action<string, string>? move = null) => new(FilePath, _what, JsonSerializerOptions.Default, move: move);
    private bool Prompted(string step) => UserPrompts.Current.Any(p => p.Key == $"{_what}: {step}");

    public void Dispose()
    {
        UserPrompts.Clear($"{_what}: load");
        UserPrompts.Clear($"{_what}: save");
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void A_missing_file_is_not_a_failure()
    {
        Assert.Equal(0, File_().Load().Value);
        Assert.False(Prompted("load"));
    }

    [Fact]
    public void Saves_and_loads()
    {
        Assert.True(File_().TrySave(new Doc { Value = 7 }));
        Assert.Equal(7, File_().Load().Value);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    public void A_damaged_file_is_kept_aside_and_a_fresh_one_can_be_saved(string damaged)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, damaged);
        var file = File_();

        Assert.Equal(0, file.Load().Value);
        Assert.Equal(damaged, File.ReadAllText(Assert.Single(Directory.GetFiles(Path.GetDirectoryName(FilePath)!, "*.corrupt-*"))));
        Assert.True(file.TrySave(new Doc { Value = 1 }));
    }

    [Fact]
    public void A_damaged_file_that_cannot_be_set_aside_is_never_overwritten()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "{ not json");
        var file = File_((_, _) => throw new IOException("in use"));
        file.Load();

        Assert.False(file.TrySave(new Doc { Value = 1 }));
        Assert.Equal("{ not json", File.ReadAllText(FilePath));
    }

    [Fact]
    public void A_save_that_fails_asks_the_user_and_the_next_good_one_takes_the_prompt_down()
    {
        var folder = Path.GetDirectoryName(FilePath)!;
        File.WriteAllText(folder, "a file where the folder should be");
        var file = File_();

        Assert.False(file.TrySave(new Doc()));
        Assert.True(Prompted("save"));

        File.Delete(folder);
        Assert.True(file.TrySave(new Doc()));
        Assert.False(Prompted("save"));
    }
}
