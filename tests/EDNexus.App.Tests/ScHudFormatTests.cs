using EDNexus.App.Services.StarCitizen;

namespace EDNexus.App.Tests;

/// <summary>HUD units for distances and countdowns, per the official field catalog's summarize rules.</summary>
public sealed class ScHudFormatTests
{
    [Theory]
    [InlineData(-5, "0 m")]
    [InlineData(0, "0 m")]
    [InlineData(999.4, "999 m")]
    [InlineData(999.6, "1000 m")]          // the unit is picked on the unrounded value
    [InlineData(1_000, "1.0 km")]
    [InlineData(12_345, "12.3 km")]
    [InlineData(12_350, "12.4 km")]        // an exact tie rounds up
    [InlineData(2_500_000, "2.50 Mm")]
    [InlineData(12_345_000_000, "12.35 Gm")]
    public void Distance_uses_the_HUD_units(double metres, string expected) => Assert.Equal(expected, ScHudFormat.Distance(metres));

    [Theory]
    [InlineData(-1, "0:00")]
    [InlineData(0.2, "0:01")]              // rounded up
    [InlineData(90, "1:30")]
    [InlineData(3_599.5, "1:00:00")]
    [InlineData(3_725, "1:02:05")]
    public void Duration_is_m_ss_or_h_mm_ss(double seconds, string expected) => Assert.Equal(expected, ScHudFormat.Duration(seconds));
}
