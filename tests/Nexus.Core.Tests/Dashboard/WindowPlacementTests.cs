using System.Collections.Generic;
using System.Text.Json;
using Xunit;
using Nexus.Core.Dashboard;

namespace Nexus.Core.Tests.Dashboard;

public class WindowPlacementTests
{
    private static readonly ScreenArea Left = new("Left", 0, 0, 1920, 1040, 1, true);
    private static readonly ScreenArea Right = new("Right", 1920, 0, 2560, 1400, 1, false);

    private static PopOutCard Saved(double x, double y, double w = 500, double h = 400, ScreenArea? on = null, double scaling = 1)
        => new() { X = x, Y = y, Width = w, Height = h, Screen = on?.Name, ScreenX = on?.X ?? 0, ScreenY = on?.Y ?? 0, Scaling = scaling };

    private static WindowSpot? Fit(PopOutCard saved, params ScreenArea[] screens)
        => WindowPlacement.Fit(saved, screens, 320, 160, 484, 480);

    private static void AssertFullyOn(ScreenArea s, WindowSpot spot)
    {
        Assert.True(spot.X >= s.X && spot.Y >= s.Y, $"{spot} starts off {s}");
        Assert.True(spot.X + (spot.Width + WindowPlacement.FrameWidth) * s.Scaling <= s.X + s.Width + 1, $"{spot} runs off the right of {s}");
        Assert.True(spot.Y + (spot.Height + WindowPlacement.FrameHeight) * s.Scaling <= s.Y + s.Height + 1, $"{spot} runs off the bottom of {s}");
    }

    [Fact]
    public void Unchanged_monitors_give_back_exactly_what_was_saved()
        => Assert.Equal(new WindowSpot(2000, 100, 500, 400), Fit(Saved(2000, 100, on: Right), Left, Right));

    [Fact]
    public void A_monitor_that_moved_takes_its_window_along()
        => Assert.Equal(new WindowSpot(-2480, 100, 500, 400), Fit(Saved(2000, 100, on: Right), Left, Right with { X = -2560 }));

    [Fact]
    public void A_missing_monitor_sends_the_window_to_the_primary_one()
    {
        var spot = Fit(Saved(4000, 1100, on: Right), Right with { Name = "Other", X = -2560 }, Left)!.Value;
        AssertFullyOn(Left, spot);
        Assert.Equal((500, 400), (spot.Width, spot.Height));
    }

    [Fact]
    public void Without_monitor_names_the_one_under_the_window_is_used()
        => Assert.Equal(new WindowSpot(2000, 100, 500, 400),
            Fit(Saved(2000, 100), Left with { Name = null }, Right with { Name = null }));

    [Fact]
    public void Two_identical_monitors_are_told_apart_by_place()
    {
        var a = Left with { Name = "Same" };
        var b = Right with { Name = "Same" };
        Assert.Equal(2000, Fit(Saved(2000, 100, on: b), a, b)!.Value.X);
        Assert.Equal(100, Fit(Saved(100, 100, on: a), b, a)!.Value.X);
    }

    [Fact]
    public void A_change_of_scaling_keeps_the_size_and_the_window_on_the_monitor()
    {
        var hiDpi = Right with { Scaling = 2 };
        var spot = Fit(Saved(3900, 900, on: Right), Left, hiDpi)!.Value;
        AssertFullyOn(hiDpi, spot);
        Assert.Equal((500, 400), (spot.Width, spot.Height));

        // From 150% to 100%: 300 px in from the corner was 200 units, and is 200 px now.
        Assert.Equal(2120, Fit(Saved(2220, 0, on: Right, scaling: 1.5), Left, Right)!.Value.X);
    }

    [Fact]
    public void A_smaller_monitor_shrinks_the_window_even_below_its_minimum()
    {
        var small = new ScreenArea("Right", 0, 0, 300, 180, 1, true);
        var spot = Fit(Saved(2000, 100, 2000, 1300, Right), small)!.Value;
        AssertFullyOn(small, spot);
        Assert.True(spot.Width < 320);
    }

    public static IEnumerable<TheoryDataRow<double, double, double, double, double>> Damaged()
    {
        double[] values = [double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue, double.MinValue, 0, -1, 1e10];
        foreach (var place in values)
            foreach (var size in values)
                foreach (var scaling in values)
                    yield return new(place, -place, size, size, scaling);
    }

    [Theory]
    [MemberData(nameof(Damaged))]
    public void Damaged_numbers_still_land_on_a_monitor(double x, double y, double w, double h, double scaling)
    {
        foreach (var on in new ScreenArea?[] { null, Left, Right, new ScreenArea("Gone", x, y, 1, 1, 1, false) })
        {
            var spot = Fit(Saved(x, y, w, h, on, scaling), Left, Right)!.Value;
            Assert.True(spot.Width >= 320 && spot.Height >= 160, spot.ToString());
            AssertFullyOn(spot.X >= Right.X ? Right : Left, spot);
        }
    }

    [Fact]
    public void No_usable_monitor_leaves_the_placement_to_the_system()
    {
        Assert.Null(Fit(Saved(0, 0)));
        Assert.Null(Fit(Saved(0, 0), new ScreenArea("x", 0, 0, 0, 0, 1, true), new ScreenArea("y", double.NaN, 0, 100, 100, 1, false)));
    }

    [Fact]
    public void Nothing_about_pop_outs_is_written_until_a_card_is_popped_out()
    {
        Assert.DoesNotContain("PopOuts", JsonSerializer.Serialize(new DashboardSettings()));
        Assert.Null(JsonSerializer.Deserialize<DashboardSettings>("{}")!.PopOuts);
    }

    [Fact]
    public void Placements_read_back_as_saved_and_out_of_range_numbers_never_break_the_file()
    {
        var card = Saved(-1500, 20, on: Right, scaling: 1.25);
        (card.Id, card.Open, card.Maximized) = ("ship", true, true);
        var json = JsonSerializer.Serialize(new DashboardSettings { PopOuts = [card] });
        Assert.Equal(json, JsonSerializer.Serialize(JsonSerializer.Deserialize<DashboardSettings>(json)));

        // 1e999 reads as infinity, which JSON cannot write back.
        var damaged = JsonSerializer.Deserialize<DashboardSettings>("""{"PopOuts":[{"Id":"ship","X":1e999,"Width":-1e999}]}""")!;
        Assert.Equal((0, 0), (damaged.PopOuts![0].X, damaged.PopOuts[0].Width));
        JsonSerializer.Serialize(damaged);
    }
}
