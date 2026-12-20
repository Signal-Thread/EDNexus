using Nexus.UI.Services;
using OrbitOS.App.Settings;

namespace OrbitOS.App.Tests;

/// <summary>The OrbitOS shell: identity, settings store and first-run import hook, licence list.</summary>
public class OrbitOSShellTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EDNexus.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("EDNexus.slnx not found above the test output.");
    }

    [Fact]
    public void Identity_is_OrbitOS()
    {
        Assert.Equal("OrbitOS", OrbitOSApp.Identity.Name);
        Assert.StartsWith("OrbitOS", OrbitOSApp.Identity.UserAgent("Wiki"), StringComparison.Ordinal);
        Assert.Equal(
            "This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.",
            OrbitOSApp.Disclaimer);
        Assert.Equal("orbitos.dashboard-layout", OrbitOSApp.LayoutFile.KindMarker);
    }

    [Fact]
    public void Settings_default_path_is_in_the_OrbitOS_folder()
        => Assert.Contains("OrbitOS", OrbitOSSettingsStore.DefaultPath(), StringComparison.Ordinal);

    private sealed class FakeImporter(bool result, bool @throw = false) : ISettingsImporter
    {
        public int Calls { get; private set; }

        public bool TryImport(OrbitOSSettings target)
        {
            Calls++;
            if (@throw) throw new InvalidOperationException("boom");
            if (result) target.ShieldAdvice = true;
            return result;
        }
    }

    [Fact]
    public void First_run_runs_the_importers_and_saves_what_they_imported()
    {
        var dir = Directory.CreateTempSubdirectory("orbitos-settings-");
        try
        {
            var path = Path.Combine(dir.FullName, "settings.json");
            var failing = new FakeImporter(result: false, @throw: true);
            var importer = new FakeImporter(result: true);

            var settings = new OrbitOSSettingsStore(path).LoadOrImport([failing, importer]);

            Assert.Equal(1, failing.Calls);
            Assert.Equal(1, importer.Calls);
            Assert.True(settings.ShieldAdvice);
            Assert.True(new OrbitOSSettingsStore(path).Load().ShieldAdvice);

            // Not a first run any more: the importers are left alone.
            var again = new FakeImporter(result: true);
            new OrbitOSSettingsStore(path).LoadOrImport([again]);
            Assert.Equal(0, again.Calls);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Licence_list_parses_and_names_every_licence()
    {
        using var stream = File.OpenRead(Path.Combine(RepoRoot(), "src", "OrbitOS.App", "Assets", "third-party-licenses.json"));
        var entries = ThirdPartyLicenseCatalog.Parse(stream);
        Assert.NotEmpty(entries);
        Assert.DoesNotContain(entries, e => e.License is "UNKNOWN" || e.License.StartsWith("SEE FILE", StringComparison.Ordinal));
        Assert.Contains(entries, e => e.Name.StartsWith("Grpc.", StringComparison.Ordinal));
        Assert.Contains(entries, e => e.License == "LicenseRef-StarCitizen-Developer-Terms");
        // Elite's data services are EDNexus's, not OrbitOS's.
        Assert.DoesNotContain(entries, e => e.Name is "EDSM" or "Spansh" or "Inara");
    }
}
