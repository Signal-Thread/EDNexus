using EDNexus.Core.Backup;
using EDNexus.Core.Settings;
using StarCitizen.GameLog;
using Nexus.Core.Backup;

namespace EDNexus.App.Services;

/// <summary>
/// Backs the keybinds of Elite Dangerous and Star Citizen up while <see cref="KeybindBackupSettings.Enabled"/> is on:
/// once at start, then every <see cref="Interval"/> (a new snapshot is only written when the files changed), and
/// on demand from Settings. Runs off the UI thread; one run at a time.
/// </summary>
public sealed class KeybindBackupMonitor : IDisposable
{
    /// <summary>How often the keybind folders are checked for changes.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);

    private readonly AppSettings _settings;
    private readonly Action<Exception> _onError;
    private readonly KeybindBackupService _service = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Timer? _timer;

    public KeybindBackupMonitor(AppSettings settings, Action<Exception> onError)
    {
        _settings = settings;
        _onError = onError;
    }

    /// <summary>When the last run finished (local time), or null before the first.</summary>
    public DateTime? LastRun { get; private set; }

    /// <summary>The last run's per-game results; empty before the first.</summary>
    public IReadOnlyList<KeybindBackupResult> LastResults { get; private set; } = [];

    /// <summary>The folder the last run wrote to, or null when there was none to write to.</summary>
    public string? LastFolder { get; private set; }

    /// <summary>Raised (on a worker thread) after each run.</summary>
    public event Action? Ran;

    /// <summary>Start the periodic check. The first one runs at once.</summary>
    public void Start() => _timer ??= new Timer(_ => Tick(), null, TimeSpan.Zero, Interval);

    private void Tick()
    {
        if (!_settings.KeybindBackup.Enabled) return;
        RunAsync().ContinueWith(t => _onError(t.Exception!.GetBaseException()), TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>
    /// Back up now, whether or not the periodic backup is on. Returns null (and does nothing) when there is no
    /// folder to back up to: no OneDrive and none set in Settings.
    /// </summary>
    public async Task<IReadOnlyList<KeybindBackupResult>?> RunAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(RunCore).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private IReadOnlyList<KeybindBackupResult>? RunCore()
    {
        var cfg = _settings.KeybindBackup;
        var folder = OneDrivePaths.BackupFolder(cfg.Folder, EDNexus.Core.EDNexusApp.Identity);
        LastFolder = folder;
        if (folder is null)
        {
            LastResults = [];
            LastRun = DateTime.Now;
            Ran?.Invoke();
            return null;
        }

        var results = new[]
        {
            _service.Backup(folder, KeybindSources.EliteDangerous,
                KeybindSources.EliteFiles(KeybindSources.EliteBindingFolders()), cfg.KeepSnapshots),
            _service.Backup(folder, KeybindSources.StarCitizen,
                KeybindSources.StarCitizenFiles(StarCitizenChannelFolders()), cfg.KeepSnapshots),
        };
        LastResults = results;
        LastRun = DateTime.Now;
        Ran?.Invoke();
        return results;
    }

    /// <summary>
    /// Star Citizen channel folders (LIVE, PTU, ...) that exist: those beside the Game.log chosen in settings,
    /// and every channel the Game.log finder knows about (launcher log, common install folders).
    /// </summary>
    private IEnumerable<string> StarCitizenChannelFolders()
    {
        var dirs = new List<string>();
        var configured = _settings.StarCitizen.GameLogPath;
        if (!string.IsNullOrWhiteSpace(configured) && Path.GetDirectoryName(configured) is { } channel)
        {
            // Its siblings too: a Game.log under LIVE means PTU may sit next to it.
            dirs.Add(channel);
            if (Path.GetDirectoryName(channel) is { } root)
                dirs.AddRange(GameLogPaths.Channels.Select(c => Path.Combine(root, c)));
        }
        dirs.AddRange(GameLogPaths.Candidates().Select(Path.GetDirectoryName).OfType<string>());
        return dirs.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists);
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
    }
}
