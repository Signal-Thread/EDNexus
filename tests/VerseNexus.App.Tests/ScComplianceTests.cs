using System.Text.Json;
using VerseNexus.App.Resources;
using VerseNexus.App.ViewModels;
using VerseNexus.App.Settings;

namespace VerseNexus.App.Tests;

/// <summary>
/// Star Citizen Developer Terms (#371, #384): data-use defaults, the identifiers community lookups may send,
/// and the independence disclaimer's exact wording.
/// </summary>
public class ScComplianceTests
{
    private const string RequiredDisclaimer =
        "This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.";

    [Fact]
    public void Community_lookups_are_off_for_a_new_install()
    {
        Assert.False(new VerseNexusSettings().UseCommunityData);
        Assert.False(new VerseNexusSettings().Discord.Enabled);
    }

    [Fact]
    public void The_old_default_on_key_is_ignored_so_existing_settings_start_off()
    {
        // Saved by earlier builds whether or not the player ever chose: not a choice we can honour.
        // The key is the one EDNexus's StarCitizen section used, so the import (#408) carries the same rule over.
        var json = """{ "UseCommunityData": true }""";
        var settings = JsonSerializer.Deserialize<VerseNexusSettings>(json)!;
        Assert.False(settings.UseCommunityData);
    }

    [Fact]
    public void The_opt_in_round_trips_under_its_new_key()
    {
        var settings = new VerseNexusSettings { UseCommunityData = true };
        settings.Discord.Enabled = true;

        var json = JsonSerializer.Serialize(settings);
        Assert.Contains("\"CommunityDataOptIn\":true", json);
        Assert.DoesNotContain("\"UseCommunityData\"", json);

        var back = JsonSerializer.Deserialize<VerseNexusSettings>(json)!;
        Assert.True(back.UseCommunityData);
        Assert.True(back.Discord.Enabled);
    }

    [Theory]
    [InlineData("DRAK_Cutlass_Black", "AEGS_Gladius", "DRAK_Cutlass_Black")]
    [InlineData(null, "AEGS_Gladius", "AEGS_Gladius")]
    [InlineData("  ", " AEGS_Gladius ", "AEGS_Gladius")]
    [InlineData("", null, null)]
    public void Spec_lookups_send_only_a_ship_class_name(string? telemetryClass, string? logClass, string? expected)
        => Assert.Equal(expected, StarCitizenViewModel.SpecLookupKey(telemetryClass, logClass));

    [Fact]
    public void Disclaimer_has_the_exact_wording_the_terms_require()
    {
        Assert.Equal(RequiredDisclaimer, StarCitizenStrings.Disclaimer);
        Assert.Contains(RequiredDisclaimer, StarCitizenStrings.AboutNotice);
    }

    [Fact]
    public void Mode_disclosure_names_the_support_and_privacy_contact()
    {
        Assert.Contains(StarCitizenStrings.SupportContact, StarCitizenStrings.ModeDisclosure);
        Assert.Contains(StarCitizenStrings.SupportContact, StarCitizenStrings.AboutNotice);
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("docs/STAR_CITIZEN.md")]
    [InlineData("docs/VERSENEXUS.md")]
    [InlineData("packaging/notices/VerseNexus-THIRD-PARTY-NOTICES.txt")]
    public void Docs_carry_the_disclaimer(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EDNexus.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var text = File.ReadAllText(Path.Combine(dir!.FullName, relative));
        Assert.Contains(RequiredDisclaimer, text.Replace("\r\n", " ").Replace('\n', ' '));
    }
}
