using System.Diagnostics;
using Nexus.Core;

namespace OrbitOS.App.Settings;

/// <summary>
/// Carries a player's data over from VerseNexus, the working name the Star Citizen app shipped under in the
/// v1.0.0-rc pre-release, to the OrbitOS data folder on OrbitOS's first run.
/// </summary>
/// <remarks>
/// <para>Runs before the settings are loaded, and so before the EDNexus importer (#408): a pre-release player
/// keeps the settings they already had in VerseNexus instead of importing EDNexus's again. Once
/// <c>settings.json</c> is in the OrbitOS folder the store no longer treats the launch as a first run, so no
/// importer runs.</para>
/// <para>Copies, never moves: the VerseNexus folder is left exactly as it was. Only when the OrbitOS folder has
/// no settings yet (neither <c>settings.json</c> nor its <c>.bak</c>) and the VerseNexus folder has some. Every
/// file is copied (settings, backup, logs, anything else) except downloaded updates, and an existing file in the
/// OrbitOS folder is never overwritten. Never throws: problems are logged and the app starts as it would have.</para>
/// </remarks>
public static class VerseNexusDataMigration
{
    /// <summary>The pre-release's identity: its data folder is a sibling of OrbitOS's (same base folder).</summary>
    internal static AppIdentity LegacyIdentity { get; } = new("VerseNexus");

    /// <summary>Folders not worth carrying over: VerseNexus's downloaded installers.</summary>
    private static readonly string[] SkippedFolders = ["updates"];

    /// <summary>Copies the VerseNexus data folder into OrbitOS's when OrbitOS has no settings yet.</summary>
    /// <returns>Whether anything was copied.</returns>
    public static bool Run()
    {
        if (LegacyIdentity.DataDirectory() is not { } source || OrbitOSApp.Identity.DataDirectory() is not { } target)
            return false;
        return Run(source, target);
    }

    /// <summary>As <see cref="Run()"/>, with the two folders given (tests pass temporary ones).</summary>
    /// <param name="sourceDirectory">The VerseNexus data folder.</param>
    /// <param name="targetDirectory">The OrbitOS data folder.</param>
    internal static bool Run(string sourceDirectory, string targetDirectory)
    {
        try
        {
            if (HasSettings(targetDirectory) || !HasSettings(sourceDirectory)) return false;

            var copied = CopyTree(sourceDirectory, targetDirectory);
            Trace.TraceInformation($"Data migration: copied {copied} file(s) from {sourceDirectory} to {targetDirectory}.");
            return copied > 0;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Data migration: could not copy the VerseNexus data folder: {ex.Message}");
            return false;
        }
    }

    private static bool HasSettings(string directory)
    {
        var settings = Path.Combine(directory, "settings.json");
        return File.Exists(settings) || File.Exists(settings + ".bak");
    }

    /// <summary>Copies every file under <paramref name="source"/> that is not already in <paramref name="target"/>.</summary>
    private static int CopyTree(string source, string target)
    {
        var copied = 0;
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var destination = Path.Combine(target, Path.GetFileName(file));
            if (File.Exists(destination)) continue;
            try
            {
                File.Copy(file, destination, overwrite: false);
                copied++;
            }
            catch (IOException ex)
            {
                Trace.TraceWarning($"Data migration: skipped {file}: {ex.Message}");
            }
        }
        foreach (var dir in Directory.EnumerateDirectories(source))
        {
            var name = Path.GetFileName(dir);
            if (SkippedFolders.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            copied += CopyTree(dir, Path.Combine(target, name));
        }
        return copied;
    }
}
