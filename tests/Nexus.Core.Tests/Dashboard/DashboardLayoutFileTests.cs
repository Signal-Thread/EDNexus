using System.Linq;
using Xunit;
using Nexus.Core.Dashboard;

namespace Nexus.Core.Tests.Dashboard;

public class DashboardLayoutFileTests
{
    private static readonly DashboardLayoutFile File = DashboardLayoutFile.For(new AppIdentity("EDNexus"));

    [Fact]
    public void An_apps_file_is_named_after_it()
    {
        Assert.Equal("ednexus.dashboard-layout", File.KindMarker);
        Assert.Equal("ednexus-dashboard-layout.json", File.DefaultFileName);
    }

    [Fact]
    public void Another_apps_layout_is_refused()
    {
        var verse = DashboardLayoutFile.For(new AppIdentity("VerseNexus"));
        Assert.Null(File.TryRead(verse.Write(new[] { Card("sc.pilot", 0) })));
        Assert.NotNull(verse.TryRead(verse.Write(new[] { Card("sc.pilot", 0) })));
    }

    [Fact]
    public void A_layout_with_no_kind_is_read_as_the_apps_own()
        => Assert.NotNull(File.TryRead("""{ "Version": 1, "Cards": [ { "Id": "market" } ] }"""));

    private static CardLayout Card(string id, int order, bool visible = true, double width = 452, bool collapsed = false)
        => new() { Id = id, Order = order, Visible = visible, Width = width, Collapsed = collapsed };

    [Fact]
    public void An_exported_layout_reads_back_exactly()
    {
        var original = new[]
        {
            Card("market", 0, width: 920, collapsed: true),
            Card("location", 1, visible: false),
            Card("exobio", 2),
        };

        var read = File.TryRead(File.Write(original));

        Assert.NotNull(read);
        Assert.Equal(original.Select(c => c.Id), read!.Select(c => c.Id));
        Assert.Equal(920, read[0].Width);
        Assert.True(read[0].Collapsed);
        Assert.False(read[1].Visible);
    }

    [Fact]
    public void An_export_carries_the_layout_and_nothing_else()
    {
        // The point of a separate file is that a credential never travels with the arrangement.
        var json = File.Write(new[] { Card("market", 0) });

        Assert.Contains("ednexus.dashboard-layout", json);
        Assert.Contains("market", json);
        Assert.DoesNotContain("ApiKey", json);
        Assert.DoesNotContain("InstallId", json);
        Assert.DoesNotContain("Inara", json);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json at all")]
    [InlineData("{ }")]
    [InlineData("[]")]
    public void Junk_is_rejected_rather_than_throwing(string? json)
        => Assert.Null(File.TryRead(json));

    [Fact]
    public void Another_apps_json_is_rejected_by_the_kind_marker()
    {
        const string other = """{ "Kind": "some.other.app", "Version": 1, "Cards": [ { "Id": "market" } ] }""";
        Assert.Null(File.TryRead(other));
    }

    [Fact]
    public void A_newer_format_version_is_rejected_rather_than_guessed_at()
    {
        var future = $$"""
        { "Kind": "{{File.KindMarker}}", "Version": 99, "Cards": [ { "Id": "market" } ] }
        """;
        Assert.Null(File.TryRead(future));
    }

    [Fact]
    public void Entries_without_an_id_are_dropped_because_they_match_no_card()
    {
        var json = $$"""
        { "Kind": "{{File.KindMarker}}", "Version": 1,
          "Cards": [ { "Id": "", "Order": 0 }, { "Id": "market", "Order": 1 } ] }
        """;

        var read = File.TryRead(json);
        Assert.NotNull(read);
        Assert.Equal("market", Assert.Single(read!).Id);
    }

    [Fact]
    public void A_document_with_no_usable_cards_is_treated_as_not_a_layout()
    {
        var json = $$"""{ "Kind": "{{File.KindMarker}}", "Version": 1, "Cards": [] }""";
        Assert.Null(File.TryRead(json));
    }

    [Fact]
    public void An_import_from_another_machine_still_merges_tolerantly()
    {
        // The exporting machine had a card this build no longer has, and lacked one this build added.
        var exported = File.Write(new[]
        {
            Card("retired_card", 0),
            Card("market", 1, width: 920),
            Card("location", 2, visible: false),
        });

        var imported = File.TryRead(exported);
        Assert.NotNull(imported);

        var merged = DashboardLayout.Merge(
            new[]
            {
                new CardDefaults("location", 452),
                new CardDefaults("market", 452),
                new CardDefaults("engineers", 452),
            },
            imported);

        Assert.Equal(new[] { "market", "location", "engineers" }, merged.Select(c => c.Id));
        Assert.Equal(920, merged.Single(c => c.Id == "market").Width);
        Assert.False(merged.Single(c => c.Id == "location").Visible);
        Assert.True(merged.Single(c => c.Id == "engineers").Visible);   // new card, never imported hidden
        Assert.DoesNotContain(merged, c => c.Id == "retired_card");
    }

    [Fact]
    public void An_imported_document_does_not_alias_the_layout_it_was_written_from()
    {
        var source = new[] { Card("market", 0, width: 452) };
        var read = File.TryRead(File.Write(source))!;

        read[0].Width = 920;
        Assert.Equal(452, source[0].Width);
    }

    [Fact]
    public void An_exported_layout_carries_the_columns_cards_were_placed_in()
    {
        var source = new[] { Card("market", 0), Card("location", 1) };
        source[0].Column = 2;

        var read = File.TryRead(File.Write(source))!;

        Assert.Equal(2, read.Single(c => c.Id == "market").Column);
        Assert.Equal(CardLayout.AutoColumn, read.Single(c => c.Id == "location").Column);
    }

    [Fact]
    public void A_layout_exported_before_cards_could_be_placed_by_hand_still_imports()
    {
        // No "column" anywhere — every card must come back on automatic placement, not pinned to
        // column 0, which is what a plain int default would have given us.
        const string legacy = """
        {
          "kind": "ednexus.dashboard-layout",
          "version": 1,
          "cards": [
            { "id": "market", "order": 0, "visible": true, "width": 920, "collapsed": false },
            { "id": "location", "order": 1, "visible": true, "width": 452, "collapsed": false }
          ]
        }
        """;

        var read = File.TryRead(legacy);

        Assert.NotNull(read);
        Assert.All(read!, c => Assert.Equal(CardLayout.AutoColumn, c.Column));
    }
}
