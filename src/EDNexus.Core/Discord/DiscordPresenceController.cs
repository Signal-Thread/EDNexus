using EDNexus.Core.Settings;
using EDNexus.Core.State;
using Nexus.Core.Discord;

namespace EDNexus.Core.Discord;

/// <summary>
/// Owns the lifetime of the <see cref="DiscordPresenceService"/> so the commander's Discord settings
/// can be changed live: turning presence off tears the service down (clearing the presence and closing
/// the IPC connection to Discord), turning it back on reconnects with a fresh client, and privacy
/// changes are pushed onto the running service without a reconnect.
/// </summary>
/// <remarks>
/// <para>
/// An optional pause predicate takes the presence down without touching the commander's settings, e.g.
/// the Elite presence while the app is in Star Citizen mode, so two presences from one app never fight
/// over the same Discord profile. Call <see cref="Refresh"/> when it flips: pausing disposes the service
/// (clearing the presence and closing the connection), resuming reconnects if presence is enabled.
/// </para>
/// <see cref="Apply"/> is called from the UI thread while <see cref="CommanderState"/> changes arrive
/// on the journal thread; the swap is serialised here and the service guards its own sends.
/// </remarks>
public sealed class DiscordPresenceController : IDisposable
{
    private readonly CommanderState? _state;
    private readonly Func<DiscordPrivacyOptions, DiscordPresencePayload?>? _payloadSource;
    private readonly Func<IDiscordRpcClient> _clientFactory;
    private readonly Func<bool>? _isSuppressed;
    private readonly Func<bool>? _isPaused;
    private readonly TimeSpan _minInterval;
    private readonly Func<double?>? _creditsPerHour;
    private readonly object _gate = new();

    private DiscordPresenceService? _service;
    private bool _enabled;
    private DiscordPrivacyOptions _privacy = DiscordPrivacyOptions.Default;
    private bool _disposed;

    /// <param name="state">The live commander picture to mirror. Never written to.</param>
    /// <param name="clientFactory">
    /// Creates a fresh Discord transport each time presence is (re-)enabled. It must not throw; return
    /// <see cref="NoOpDiscordRpcClient.Instance"/> when the real client can't be constructed.
    /// </param>
    /// <param name="isSuppressed">Forwarded to the service; see <see cref="DiscordPresenceService"/>.</param>
    /// <param name="creditsPerHour">Forwarded to the service: this session's net credits per hour, or null.</param>
    /// <param name="isPaused">
    /// Optional live predicate; while it returns true no service runs, whatever the settings say. Read on
    /// <see cref="Apply"/> and <see cref="Refresh"/>.
    /// </param>
    public DiscordPresenceController(
        CommanderState state, Func<IDiscordRpcClient> clientFactory, Func<bool>? isSuppressed = null,
        Func<double?>? creditsPerHour = null, Func<bool>? isPaused = null)
        : this(state, clientFactory, isSuppressed, DiscordPresenceService.DefaultMinInterval, creditsPerHour, isPaused) { }

    /// <summary>
    /// A controller whose services take their presence from <paramref name="payloadSource"/> (see the
    /// matching <see cref="DiscordPresenceService"/> constructor) instead of <see cref="CommanderState"/>.
    /// </summary>
    /// <param name="payloadSource">Builds the presence for the given privacy choices, or null for none.</param>
    /// <param name="clientFactory">As for the <see cref="CommanderState"/> constructor.</param>
    /// <param name="isSuppressed">Forwarded to the service.</param>
    /// <param name="isPaused">Optional live predicate; while true no service runs.</param>
    public DiscordPresenceController(
        Func<DiscordPrivacyOptions, DiscordPresencePayload?> payloadSource, Func<IDiscordRpcClient> clientFactory,
        Func<bool>? isSuppressed = null, Func<bool>? isPaused = null)
        : this(payloadSource, clientFactory, isSuppressed, DiscordPresenceService.DefaultMinInterval, isPaused) { }

    /// <summary>Test-only constructor: a shortened throttle window for the services it creates.</summary>
    internal DiscordPresenceController(
        CommanderState state, Func<IDiscordRpcClient> clientFactory, Func<bool>? isSuppressed, TimeSpan minInterval,
        Func<double?>? creditsPerHour = null, Func<bool>? isPaused = null)
    {
        _creditsPerHour = creditsPerHour;
        _state = state;
        _clientFactory = clientFactory;
        _isSuppressed = isSuppressed;
        _isPaused = isPaused;
        _minInterval = minInterval;
    }

    /// <summary>Test-only constructor for a payload source: a shortened throttle window.</summary>
    internal DiscordPresenceController(
        Func<DiscordPrivacyOptions, DiscordPresencePayload?> payloadSource, Func<IDiscordRpcClient> clientFactory,
        Func<bool>? isSuppressed, TimeSpan minInterval, Func<bool>? isPaused = null)
    {
        _payloadSource = payloadSource ?? throw new ArgumentNullException(nameof(payloadSource));
        _clientFactory = clientFactory;
        _isSuppressed = isSuppressed;
        _isPaused = isPaused;
        _minInterval = minInterval;
    }

    /// <summary>True while presence is enabled and a service is connected (or trying to connect).</summary>
    public bool IsActive
    {
        get { lock (_gate) return _service is not null; }
    }

    /// <summary>The privacy choices on the running service, or null while presence is off.</summary>
    public DiscordPrivacyOptions? Privacy
    {
        get { lock (_gate) return _service?.Privacy; }
    }

    /// <summary>
    /// Bring the live integration in line with <paramref name="settings"/>: start, stop, or re-apply
    /// privacy. Idempotent — calling it again with unchanged settings does nothing.
    /// </summary>
    public void Apply(DiscordSettings settings)
    {
        var privacy = DiscordPrivacyOptions.From(settings);
        DiscordPresenceService? retired;

        lock (_gate)
        {
            if (_disposed) return;
            _enabled = settings.Enabled;
            _privacy = privacy;
            retired = ReconcileLocked(out _);
        }

        // Clears the presence and closes the pipe; done outside the lock since it talks to Discord.
        retired?.Dispose();
    }

    /// <summary>
    /// Re-evaluate the pause predicate (starting or stopping the service to match) and then the
    /// suppression predicate on the running service (see <see cref="DiscordPresenceService.Refresh"/>),
    /// e.g. right after developer mode is switched on. A payload-source controller also calls this to
    /// recompute its presence.
    /// </summary>
    public void Refresh()
    {
        DiscordPresenceService? retired;
        lock (_gate)
        {
            if (_disposed) return;
            retired = ReconcileLocked(out var created);
            if (!created) _service?.Refresh();   // a fresh service has just pushed its first presence
        }
        retired?.Dispose();
    }

    /// <summary>
    /// Caller must hold <see cref="_gate"/>. Starts, stops or re-privacies the service to match the last
    /// settings and the pause predicate; returns a retired service for the caller to dispose outside the lock.
    /// </summary>
    private DiscordPresenceService? ReconcileLocked(out bool created)
    {
        created = false;
        if (!_enabled || IsPaused())
        {
            var retired = _service;
            _service = null;
            return retired;
        }

        if (_service is null)
        {
            IDiscordRpcClient client;
            try { client = _clientFactory(); }
            catch { client = NoOpDiscordRpcClient.Instance; }   // never let a bad transport throw out
            _service = _payloadSource is not null
                ? new DiscordPresenceService(_payloadSource, client, _minInterval, _isSuppressed, _privacy)
                : new DiscordPresenceService(_state!, client, _minInterval, _isSuppressed, null, _privacy, creditsPerHour: _creditsPerHour);
            created = true;
        }
        else
        {
            _service.UpdatePrivacy(_privacy);
        }
        return null;
    }

    private bool IsPaused()
    {
        if (_isPaused is null) return false;
        try { return _isPaused(); }
        catch { return false; }   // a broken predicate must not take presence down for good
    }

    public void Dispose()
    {
        DiscordPresenceService? retired;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            retired = _service;
            _service = null;
        }
        retired?.Dispose();
    }
}
