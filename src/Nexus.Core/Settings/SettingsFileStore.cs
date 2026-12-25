using System.Text.Json;
using Nexus.Core.Telemetry;

namespace Nexus.Core.Settings;

/// <summary>
/// Saves an app's settings object (a <see cref="NexusSettings"/>) as JSON: atomically, with one
/// backup, owner-only on Unix, and never throwing. The typed loading side is
/// <see cref="SettingsFileStore{TSettings}"/>; this non-generic half lets shared services (the radio
/// player's delayed save) persist the settings without knowing the app's settings type.
/// </summary>
public abstract class SettingsFileStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private const string LoadArea = "Settings: load";
    private const string SaveArea = "Settings: save";

    private readonly string _path;

    // Several owners save the one shared settings object (the app's Apply* calls, the radio's
    // debounced volume write). Serialize them so two writes can't collide on the file.
    private readonly object _writeGate = new();

    /// <param name="path">The settings file.</param>
    protected SettingsFileStore(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        _path = path;
    }

    /// <summary>The settings file this store reads and writes.</summary>
    public string Path => _path;

    /// <summary>
    /// True when the load found no settings file and no backup: the app has not run here before. Lets a new
    /// default reach new users without changing the app for those who never touched that setting.
    /// </summary>
    public bool IsNewInstall { get; private set; }

    /// <summary>
    /// Loads the settings, falling back to the backup and then to defaults; never throws. When
    /// <paramref name="legacyPath"/> is given, a file found only there is first moved here (see
    /// <see cref="TryMigrateLegacyFile"/>). Assigns and persists <see cref="NexusSettings.InstallId"/>
    /// on first load.
    /// </summary>
    protected TSettings LoadCore<TSettings>(string? legacyPath) where TSettings : NexusSettings, new()
    {
        if (legacyPath is not null) TryMigrateLegacyFile(_path, legacyPath);

        IsNewInstall = !File.Exists(_path) && !File.Exists(BackupPath);
        var settings = LoadExisting<TSettings>(out var safeToPersist) ?? new TSettings();

        // Assign a stable anonymous id on first load and persist it. Skipped when the existing file
        // couldn't be read at all (as opposed to being absent or corrupt): saving defaults over a file
        // we merely failed to open would destroy it.
        if (string.IsNullOrWhiteSpace(settings.InstallId))
        {
            settings.InstallId = Guid.NewGuid().ToString("N");
            if (safeToPersist) Save(settings);
        }
        return settings;
    }

    /// <summary>
    /// Reads the current settings without any side effect: no InstallId assignment, no legacy
    /// migration, no quarantine, no save. Falls back to the <c>.bak</c> file, then to defaults, and
    /// never throws. For read-only tools such as the CLI harness.
    /// </summary>
    protected TSettings PeekCore<TSettings>() where TSettings : NexusSettings, new()
    {
        foreach (var candidate in new[] { _path, _path + ".bak" })
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                var parsed = JsonSerializer.Deserialize<TSettings>(File.ReadAllText(candidate));
                if (parsed is not null) return parsed;
            }
            catch (Exception ex) { Failures.Report(LoadArea, ex); }
        }
        return new TSettings();
    }

    /// <summary>The single backup of the previous good file, kept beside it.</summary>
    private string BackupPath => _path + ".bak";

    /// <summary>
    /// Set when the settings file exists but could not be read at startup (an antivirus scan, another
    /// instance mid-replace). The session then runs on the backup or defaults, so a later save would
    /// replace the real file with those; saving is refused for the session instead.
    /// </summary>
    private volatile bool _primaryUnreadable;

    /// <summary>A transient lock usually clears within a fraction of a second, so try a few times before giving up.</summary>
    private static string ReadAllTextWithRetry(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return File.ReadAllText(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 3)
            {
                Thread.Sleep(100 * (attempt + 1));
            }
        }
    }

    /// <summary>
    /// Reads the settings file, never throwing. A file that exists but cannot be parsed is moved aside
    /// to <c>settings.json.corrupt-&lt;timestamp&gt;</c> (so the next save can't overwrite it) and the last
    /// good backup, if any, is used instead. Returns null when nothing usable exists.
    /// </summary>
    /// <param name="safeToPersist">False when the file exists but could not even be opened.</param>
    private TSettings? LoadExisting<TSettings>(out bool safeToPersist) where TSettings : NexusSettings
    {
        safeToPersist = true;
        if (!File.Exists(_path)) return TryLoadBackup<TSettings>();

        try
        {
            var parsed = JsonSerializer.Deserialize<TSettings>(ReadAllTextWithRetry(_path));
            if (parsed is not null) return parsed;
            // "null" is valid JSON but not a settings document: treat like any other damage.
            QuarantineDamagedFile(new JsonException("the file held JSON null"));
        }
        catch (JsonException ex)
        {
            QuarantineDamagedFile(ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Locked or unreadable right now (e.g. mid-replace by another instance). Leave the file
            // exactly as it is, and run on the backup or defaults for this session.
            Failures.Prompt(LoadArea,
                $"Your settings could not be read, so this session runs on a backup or the defaults and changes will not be saved. Close any program using {_path}, then restart.", ex);
            safeToPersist = false;
            _primaryUnreadable = true;
        }

        return TryLoadBackup<TSettings>();
    }

    private TSettings? TryLoadBackup<TSettings>() where TSettings : NexusSettings
    {
        try
        {
            if (!File.Exists(BackupPath)) return null;
            var restored = JsonSerializer.Deserialize<TSettings>(File.ReadAllText(BackupPath));
            if (restored is not null)
                System.Diagnostics.Trace.TraceWarning($"Settings: restored from backup {BackupPath}");
            return restored;
        }
        catch (Exception ex) { Failures.Report(LoadArea, ex); return null; }
    }

    /// <summary>Renames an unparseable settings file out of the way, keeping it for recovery.</summary>
    private void QuarantineDamagedFile(JsonException damage)
    {
        Failures.Report(LoadArea, damage);
        try
        {
            var target = $"{_path}.corrupt-{DateTime.UtcNow:yyyyMMddTHHmmssfff}";
            File.Move(_path, target);
            RestrictToOwner(target);
            System.Diagnostics.Trace.TraceError($"Settings: {_path} is damaged; kept a copy at {target} and starting from the backup or defaults");
        }
        catch (Exception ex)
        {
            Failures.Report("Settings: set a damaged file aside", ex);
        }
    }

    /// <summary>
    /// One-time move of the settings file from the pre-existing Documents location to
    /// <paramref name="path"/>. Runs only when the store uses the default path and no file exists
    /// there yet. The legacy file (and its folder, when left empty) is removed so the settings
    /// stop syncing to cloud storage. Best-effort: any failure leaves the legacy file in place.
    /// </summary>
    internal static void TryMigrateLegacyFile(string path, string legacyPath)
    {
        try
        {
            if (File.Exists(path) || !File.Exists(legacyPath)) return;

            var dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) CreatePrivateDirectory(dir);

            // Copy via a temp name + rename so a crash mid-copy can't leave a truncated
            // settings.json that would shadow the still-intact legacy file on the next run.
            var tmp = path + ".migrating";
            File.Copy(legacyPath, tmp, overwrite: true);
            RestrictToOwner(tmp); // the Documents copy may have been world-readable
            File.Move(tmp, path);
            File.Delete(legacyPath);

            var legacyDir = System.IO.Path.GetDirectoryName(legacyPath);
            if (!string.IsNullOrEmpty(legacyDir) && Directory.Exists(legacyDir)
                && Directory.GetFileSystemEntries(legacyDir).Length == 0)
                Directory.Delete(legacyDir);
        }
        catch (Exception ex)
        {
            // The legacy file survives any failure here, so nothing is lost — at worst the
            // migration retries on the next launch.
            Failures.Report("Settings: move from the old folder", ex);
        }
    }

    /// <summary>Saves <paramref name="settings"/>, best-effort (see <see cref="TrySave"/>).</summary>
    public void Save(NexusSettings settings) => TrySave(settings);

    /// <summary>
    /// Like <see cref="Save"/>, but reports whether the write succeeded, so a caller that saves on a
    /// delay can try again rather than silently lose the change. Never throws.
    /// </summary>
    public bool TrySave(NexusSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_writeGate)
        {
            if (_primaryUnreadable)
            {
                // The file on disk is the real settings and could not be read at startup; what is in
                // memory is a backup or defaults. Writing it would replace (and then, via the next
                // save's backup, destroy) the original — and with it any keys and tokens the app
                // keeps there — so nothing is saved until the app is restarted with a readable file.
                System.Diagnostics.Trace.TraceWarning($"Settings: not saving; {_path} could not be read at startup and would be overwritten.");
                return false;
            }

            string? tmp = null;
            try
            {
                var dir = System.IO.Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir)) CreatePrivateDirectory(dir);

                // Write the whole document to a sibling temp file, then swap it in, so a crash or power
                // loss mid-write leaves the previous settings intact instead of a truncated file (which
                // would lose everything the app keeps there, keys and tokens included).
                tmp = _path + ".tmp";
                File.Delete(tmp);
                using (var fs = new FileStream(tmp, PrivateWriteOptions()))
                {
                    // The runtime type, so the app's own sections are written alongside the shared ones.
                    JsonSerializer.Serialize(fs, settings, settings.GetType(), Options);
                    fs.Flush(flushToDisk: true);
                }

                if (File.Exists(_path))
                {
                    try
                    {
                        // Keeps exactly one backup: the previous good version.
                        File.Replace(tmp, _path, BackupPath, ignoreMetadataErrors: true);
                        RestrictToOwner(BackupPath);
                    }
                    catch (IOException ex)
                    {
                        Failures.Report("Settings: back up", ex);
                        // Replace can be refused (e.g. a scanner briefly holding the file); a plain
                        // overwrite-move is still atomic enough and keeps the save from being lost.
                        File.Move(tmp, _path, overwrite: true);
                    }
                }
                else
                {
                    File.Move(tmp, _path);
                }
                tmp = null;
                UserPrompts.Clear(SaveArea);
                return true;
            }
            catch (Exception ex)
            {
                // A failed save must not crash the app. The disk is the user's to fix; anything else is ours.
                if (ex is IOException or UnauthorizedAccessException)
                    Failures.Prompt(SaveArea, $"Your settings could not be saved: {ex.Message} Check that the disk has room and that {_path} is not read-only.", ex);
                else
                    Failures.Report(SaveArea, ex);
                if (tmp is not null) { try { File.Delete(tmp); } catch { /* the next save replaces it */ } }
                return false;
            }
        }
    }

    // --- Owner-only permissions. Settings files hold secrets (the Elite app's Inara key and Twitch EBS token), so on
    // Unix it must not be readable by other accounts, which the default umask would otherwise allow.
    // A no-op on Windows, where the per-user LocalAppData ACL already scopes the folder.

    private const UnixFileMode OwnerFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode OwnerDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private static void CreatePrivateDirectory(string dir)
    {
        if (Directory.Exists(dir)) return; // never re-chmod a folder we didn't create (it may be shared)
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(dir);
        else Directory.CreateDirectory(dir, OwnerDirectory);
    }

    private static FileStreamOptions PrivateWriteOptions()
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = OwnerFile;
        return options;
    }

    private static void RestrictToOwner(string file)
    {
        if (OperatingSystem.IsWindows()) return;
        try { if (File.Exists(file)) File.SetUnixFileMode(file, OwnerFile); }
        catch (Exception ex) { Failures.Report("Settings: restrict access", ex); }
    }
}

/// <summary>
/// A <see cref="SettingsFileStore"/> for one app's settings type: adds the typed <see cref="Load"/>
/// and <see cref="Peek"/>.
/// </summary>
/// <typeparam name="TSettings">The app's settings document.</typeparam>
public class SettingsFileStore<TSettings> : SettingsFileStore where TSettings : NexusSettings, new()
{
    private readonly string? _legacyPath;

    /// <param name="path">The settings file.</param>
    /// <param name="legacyPath">
    /// Where the file used to live, moved to <paramref name="path"/> on <see cref="Load"/> when only it
    /// exists; null for none.
    /// </param>
    public SettingsFileStore(string path, string? legacyPath = null) : base(path) => _legacyPath = legacyPath;

    /// <summary>Loads the settings (see <see cref="SettingsFileStore.LoadCore{TSettings}"/>). Never throws.</summary>
    public TSettings Load() => LoadCore<TSettings>(_legacyPath);

    /// <summary>Reads the settings without side effects (see <see cref="SettingsFileStore.PeekCore{TSettings}"/>). Never throws.</summary>
    public TSettings Peek() => PeekCore<TSettings>();
}
