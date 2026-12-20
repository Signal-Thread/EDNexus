using Nexus.Core;
using Nexus.Core.Backup;
using Nexus.Core.Settings;

namespace Nexus.UI.Services;

/// <summary>One game whose keybinds an app backs up: its name (the backup subfolder) and where its files are now.</summary>
/// <param name="Game">Display name and backup subfolder, e.g. "Elite Dangerous".</param>
/// <param name="Files">Finds the game's current keybind files; called on a worker thread at every run.</param>
public sealed record KeybindBackupSource(string Game, Func<IReadOnlyList<KeybindFile>> Files);

/// <summary>
/// Backs the keybinds of the app's games up while <see cref="KeybindBackupSettings.Enabled"/> is on:
/// once at start, then every <see cref="Interval"/> (a new snapshot is only written when the files changed), and
/// on demand from Settings. Runs off the UI thread; one run at a time.
/// </summary>
public sealed class KeybindBackupMonitor : IDisposable
{
    /// <summary>How often the keybind folders are checked for changes.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);

    private readonly NexusSettings _settings;
    private readonly AppIdentity _identity;
    private readonly IReadOnlyList<KeybindBackupSource> _sources;
    private readonly Action<Exception> _onError;
    private readonly KeybindBackupService _service = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Timer? _timer;

    /// <summary>Create the monitor; nothing runs until <see cref="Start"/> or <see cref="RunAsync"/>.</summary>
    /// <param name="settings">The app's settings; the backup section is read at every run.</param>
    /// <param name="identity">The app, whose name the default OneDrive folder carries.</param>
    /// <param name="sources">The games to back up, in the order their results are reported.</param>
    /// <param name="onError">Called with any failure of a periodic run.</param>
    public KeybindBackupMonitor(NexusSettings settings, AppIdentity identity, IReadOnlyList<KeybindBackupSource> sources,
        Action<Exception> onError)
    {
        _settings = settings;
        _identity = identity;
        _sources = sources;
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
        var folder = OneDrivePaths.BackupFolder(cfg.Folder, _identity);
        LastFolder = folder;
        if (folder is null)
        {
            LastResults = [];
            LastRun = DateTime.Now;
            Ran?.Invoke();
            return null;
        }

        var results = _sources.Select(src => _service.Backup(folder, src.Game, src.Files(), cfg.KeepSnapshots)).ToArray();
        LastResults = results;
        LastRun = DateTime.Now;
        Ran?.Invoke();
        return results;
    }

    /// <summary>Stops the periodic check.</summary>
    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
    }
}
