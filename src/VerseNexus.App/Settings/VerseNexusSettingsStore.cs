using Nexus.Core.Settings;

namespace VerseNexus.App.Settings;

/// <summary>Loads and saves <see cref="VerseNexusSettings"/> as <c>settings.json</c> in VerseNexus's own data folder.</summary>
public sealed class VerseNexusSettingsStore : SettingsFileStore<VerseNexusSettings>
{
    /// <param name="path">The settings file; <see cref="DefaultPath"/> when null (tests pass a temporary one).</param>
    public VerseNexusSettingsStore(string? path = null) : base(path ?? DefaultPath()) { }

    /// <summary>
    /// <c>settings.json</c> in the VerseNexus folder under the per-user data folder (next to EDNexus's, ADR 0001),
    /// or in the working folder when the OS reports none.
    /// </summary>
    public static string DefaultPath()
        => System.IO.Path.Combine(VerseNexusApp.Identity.DataDirectory() ?? AppContext.BaseDirectory, "settings.json");

    /// <summary>
    /// Loads the settings. On a first run (no settings file yet) each importer may fill them in from another
    /// app's settings before they are saved for the first time; see <see cref="ISettingsImporter"/>.
    /// Never throws: a failing importer is logged and skipped.
    /// </summary>
    public VerseNexusSettings LoadOrImport(IReadOnlyList<ISettingsImporter> importers)
    {
        var firstRun = !File.Exists(Path) && !File.Exists(Path + ".bak");
        var settings = Load();
        if (!firstRun) return settings;

        var imported = false;
        foreach (var importer in importers)
        {
            try { imported |= importer.TryImport(settings); }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning($"Settings: import by {importer.GetType().Name} failed: {ex.Message}"); }
        }
        if (imported) Save(settings);
        return settings;
    }
}

/// <summary>
/// Fills a brand-new <see cref="VerseNexusSettings"/> in from somewhere else on the first run, e.g. the
/// Star Citizen section of EDNexus's settings file (#408). Must only read the source, never change it.
/// </summary>
public interface ISettingsImporter
{
    /// <summary>Copy what applies into <paramref name="target"/>. Returns whether anything was imported.</summary>
    bool TryImport(VerseNexusSettings target);
}
