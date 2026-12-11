using System.Diagnostics;
using EDNexus.Core.Settings;
using EDNexus.Plugins.Hosting;

namespace EDNexus.App.Services.Plugins;

/// <summary>
/// Gets <see cref="PluginService"/>'s settings writes onto disk: normally posted to the UI thread,
/// where every other edit of the shared settings object is serialised, but written on the calling
/// thread once the UI loop can no longer run them (<paramref name="canPost"/> is false) or after
/// <see cref="Close"/>, so a disable, grant or revoke made during or after shutdown is not applied
/// in memory and then silently dropped with the dispatcher's queue.
/// </summary>
/// <remarks>
/// Writes coalesce: each request records the latest settings object and posts one flush, and a flush
/// writes whatever is pending at that moment (or nothing, when an earlier flush already did). So a
/// flush stranded in a dead dispatcher queue costs nothing once <see cref="Close"/> has written the
/// pending settings, and nothing is written twice. Never throws.
/// </remarks>
/// <param name="save">Writes the settings file (e.g. <c>SettingsStore.TrySave</c>).</param>
/// <param name="postToUi">Runs an action on the UI thread.</param>
/// <param name="canPost">False once the UI loop has begun shutting down (a posted action may then never run). Null: always true.</param>
internal sealed class PluginSettingsSaver(Action<AppSettings> save, Action<Action> postToUi, Func<bool>? canPost = null)
{
    private readonly object _gate = new();
    private AppSettings? _pending;
    private bool _closed;

    /// <summary>Whether a requested write has not reached <c>save</c> yet.</summary>
    public bool HasPending
    {
        get { lock (_gate) return _pending is not null; }
    }

    /// <summary>Schedules a write of <paramref name="settings"/>; synchronous when the UI loop is gone or after <see cref="Close"/>.</summary>
    public void Request(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        bool direct;
        lock (_gate)
        {
            _pending = settings;
            direct = _closed;
        }
        if (!direct)
        {
            try
            {
                direct = !(canPost?.Invoke() ?? true);
                if (!direct)
                {
                    postToUi(Flush);
                    return;
                }
            }
            catch (Exception ex)
            {
                // A dispatcher that refuses work is one that will not run it.
                Trace.TraceWarning($"Plugins: could not post a settings save to the UI thread ({PluginLogText.Sanitise(ex.Message)}); saving now.");
            }
        }
        Flush();
    }

    /// <summary>Writes the pending settings, if any, on the calling thread.</summary>
    public void Flush()
    {
        AppSettings? settings;
        lock (_gate)
        {
            settings = _pending;
            _pending = null;
        }
        if (settings is null) return;
        try
        {
            save(settings);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Plugins: saving settings failed: {PluginLogText.Sanitise(ex.Message)}");
        }
    }

    /// <summary>Writes anything still pending now, and every later request synchronously. Idempotent.</summary>
    public void Close()
    {
        lock (_gate) _closed = true;
        Flush();
    }
}
