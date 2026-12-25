using Grpc.Core;
using Grpc.Net.Client;
using Sc.Game.Telemetry.V1;
using SignalThread.Internal;

namespace SignalThread.Orbit.Telemetry;

/// <summary>One game action the running game lets clients trigger (<c>TriggerableAction</c>).</summary>
/// <param name="Name">Stable engine action id, e.g. "v_lights". Send this to <see cref="ScGameActions.TriggerAsync"/>.</param>
/// <param name="Category">The game's grouping for the action, or "" when it sent none.</param>
/// <param name="Holdable">Whether the action may be held (<c>holdMs</c>) instead of tapped.</param>
public sealed record ScTriggerableAction(string Name, string Category, bool Holdable)
{
    /// <summary>A readable label for the action id ("v_toggle_landing_system" → "Landing gear").</summary>
    public string DisplayName => ScActionNames.Display(Name);
}

/// <summary>How a <see cref="ScGameActions"/> call ended.</summary>
public enum ScActionOutcome
{
    /// <summary>The game pressed the action (or returned the list).</summary>
    Ok,
    /// <summary>The game answered without a status (an older or newer build). Treat as unknown, not as done.</summary>
    Unspecified,
    /// <summary>The game does not know the action.</summary>
    UnknownAction,
    /// <summary>The action map holding the action is not active right now (e.g. not in a seat that has it).</summary>
    MapInactive,
    /// <summary>
    /// Too soon: the same action within <see cref="ScGameActions.MinRepeat"/>, or a hold of it is still pending.
    /// Reported by the game, or by the client before it sends anything.
    /// </summary>
    RateLimited,
    /// <summary>The game tried and failed.</summary>
    Failed,
    /// <summary>A hold was asked for an action that is not holdable.</summary>
    HoldNotAllowed,
    /// <summary>The game is blocking the action right now (menu, cutscene, pilot incapacitated...).</summary>
    Filtered,
    /// <summary>
    /// Refused by the client: the action is not in the list the running game returned
    /// (<see cref="ScGameActions.ListAsync"/> not called yet, or the game no longer offers it).
    /// </summary>
    NotListed,
    /// <summary>The game refused: Game Telemetry Actions is off in its options (PERMISSION_DENIED).</summary>
    ActionsDisabledInGame,
    /// <summary>The passphrase is missing or wrong (UNAUTHENTICATED).</summary>
    Unauthenticated,
    /// <summary>Too many wrong passphrases: the game refuses every client for up to a second (RESOURCE_EXHAUSTED).</summary>
    LockedOut,
    /// <summary>The game has no passphrase yet: Game Telemetry was never turned on (UNAVAILABLE from the service).</summary>
    NoPassphraseInGame,
    /// <summary>Nothing answered in time: the game is not running, or another error.</summary>
    Unreachable,
}

/// <summary>The result of <see cref="ScGameActions.TriggerAsync"/>.</summary>
/// <param name="Action">The action id that was asked for.</param>
/// <param name="Outcome">How it ended.</param>
/// <param name="Message">A sentence for the player; includes the game's own message when it sent one.</param>
public sealed record ScActionResult(string Action, ScActionOutcome Outcome, string Message)
{
    /// <summary>True when the game pressed the action.</summary>
    public bool Succeeded => Outcome == ScActionOutcome.Ok;
}

/// <summary>The result of <see cref="ScGameActions.ListAsync"/>.</summary>
/// <param name="Outcome"><see cref="ScActionOutcome.Ok"/>, or why the list could not be read.</param>
/// <param name="Actions">The actions the running game allows; empty unless <paramref name="Outcome"/> is Ok.</param>
/// <param name="Message">A sentence for the player when the list could not be read; null on success.</param>
public sealed record ScActionList(ScActionOutcome Outcome, IReadOnlyList<ScTriggerableAction> Actions, string? Message);

/// <summary>What the app calls to read the allowed actions and press one. See <see cref="ScGameActions"/>.</summary>
public interface IScGameActions
{
    /// <summary>Asks the running game which actions it lets clients trigger, and remembers the answer.</summary>
    Task<ScActionList> ListAsync(CancellationToken ct = default);

    /// <summary>Presses <paramref name="actionName"/> once, or holds it for <paramref name="holdMs"/> milliseconds.</summary>
    Task<ScActionResult> TriggerAsync(string actionName, uint? holdMs = null, CancellationToken ct = default);
}

/// <summary>
/// Player-initiated game actions through the official <c>ListTriggerableActions</c> and <c>TriggerGameAction</c>
/// RPCs (Star Citizen 5.0+). The game accepts them only while the player has <b>Game Telemetry Actions</b> on
/// in Options &gt; Comms, FOIP, VR &amp; Head Tracking (off by default).
/// </summary>
/// <remarks>
/// <para>
/// <b>Developer Terms §4:</b> call <see cref="TriggerAsync"/> only from a deliberate player input (a click, a
/// key the player bound, a physical button). Never from a telemetry update, an alert, a timer or a loop: no
/// automation and no macros. A display may update from telemetry; that update must never press anything.
/// </para>
/// <para>
/// Client-side guards, before anything is sent: only actions in the list the running game last returned
/// (<see cref="ListAsync"/>) are sent; the same action again within <see cref="MinRepeat"/>, or while a hold of
/// it is pending, is refused as <see cref="ScActionOutcome.RateLimited"/>; a hold on an action that is not
/// holdable is refused as <see cref="ScActionOutcome.HoldNotAllowed"/>.
/// </para>
/// <para>
/// Uses the same passphrase source and channel settings as <see cref="ScTelemetryClient"/>. One HTTP/2
/// connection is kept open between calls and dropped after a transport failure. Thread-safe.
/// </para>
/// </remarks>
public sealed class ScGameActions : IScGameActions, IDisposable
{
    /// <summary>The game rate-limits the same action within this window; the client refuses it first.</summary>
    public static readonly TimeSpan MinRepeat = TimeSpan.FromMilliseconds(200);

    /// <summary>The game clamps a hold to this many milliseconds; so does the client.</summary>
    public const uint MaxHoldMs = 10_000;

    /// <summary>How long a call waits for the game before it counts as unreachable.</summary>
    public static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(5);

    private readonly string _host;
    private readonly int _port;
    private readonly Func<ScTelemetryPassphrase?> _passphrase;
    private readonly TimeProvider _time;
    private readonly object _lock = new();
    private readonly Dictionary<string, (long At, long BusyUntil)> _recent = new(StringComparer.Ordinal);
    private Dictionary<string, ScTriggerableAction>? _allowed;
    private GrpcChannel? _channel;
    private bool _disposed;

    /// <summary>
    /// Creates the action client for <paramref name="host"/>:<paramref name="port"/>. Nothing connects until the
    /// first call. <paramref name="passphrase"/> is asked before every call, as <see cref="ScTelemetryClient"/> does.
    /// </summary>
    /// <param name="host">The game's host; loopback unless the player set Local Services Access to External.</param>
    /// <param name="port">The game's <c>grpc.client.server.port</c>.</param>
    /// <param name="passphrase">Passphrase source, asked before every call; null or a null result sends none.</param>
    /// <param name="time">Clock for the repeat guard; tests pass a fake. Null: the system clock.</param>
    public ScGameActions(string host = ScTelemetryProbe.DefaultHost, int port = ScTelemetryProbe.DefaultPort,
        Func<ScTelemetryPassphrase?>? passphrase = null, TimeProvider? time = null)
    {
        _host = host;
        _port = port;
        _passphrase = passphrase ?? (static () => null);
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The list the running game last returned, or null before a successful <see cref="ListAsync"/>.</summary>
    public IReadOnlyCollection<ScTriggerableAction>? Allowed
    {
        get { lock (_lock) return _allowed?.Values.ToList(); }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Never throws (cancellation aside). A failed call forgets the last list, so nothing is sent until the running
    /// game lists its actions again (it may be another run of the game on the same port).
    /// </remarks>
    public async Task<ScActionList> ListAsync(CancellationToken ct = default)
    {
        try
        {
            var response = await Client().ListTriggerableActionsAsync(new ListTriggerableActionsRequest(),
                headers: ScTelemetryClient.AuthHeaders(_passphrase()), deadline: Deadline(), cancellationToken: ct).ConfigureAwait(false);
            var actions = response.Actions
                .Where(a => !string.IsNullOrEmpty(a.ActionName))
                .Select(a => new ScTriggerableAction(a.ActionName, a.Category ?? "", a.Holdable))
                .DistinctBy(a => a.Name, StringComparer.Ordinal)
                .ToList();
            lock (_lock) _allowed = actions.ToDictionary(a => a.Name, StringComparer.Ordinal);
            return new ScActionList(ScActionOutcome.Ok, actions, null);
        }
        catch (Exception ex) when (Failure(ex, ct) is { } outcome)
        {
            lock (_lock) _allowed = null;
            return new ScActionList(outcome, [], Describe(outcome, null));
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Only from a deliberate player input (see the class remarks). <paramref name="holdMs"/> 0 or null is a tap;
    /// more is clamped to <see cref="MaxHoldMs"/>. Never throws (cancellation aside).
    /// </remarks>
    public async Task<ScActionResult> TriggerAsync(string actionName, uint? holdMs = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(actionName);
        var hold = holdMs is > 0 ? Math.Min(holdMs.Value, MaxHoldMs) : (uint?)null;
        long pressedAt;

        lock (_lock)
        {
            if (_allowed is null || !_allowed.TryGetValue(actionName, out var action))
                return Result(actionName, ScActionOutcome.NotListed, null);
            if (hold is not null && !action.Holdable)
                return Result(actionName, ScActionOutcome.HoldNotAllowed, null);
            var now = _time.GetTimestamp();
            if (_recent.TryGetValue(actionName, out var last)
                && (_time.GetElapsedTime(last.At, now) < MinRepeat || now < last.BusyUntil))
                return Result(actionName, ScActionOutcome.RateLimited, null);
            var busyUntil = hold is { } ms ? now + (long)(ms / 1000.0 * _time.TimestampFrequency) : now;
            _recent[actionName] = (now, busyUntil);
            pressedAt = now;
        }

        try
        {
            var request = new TriggerGameActionRequest { ActionName = actionName };
            if (hold is { } h) request.HoldMs = h;
            var response = await Client().TriggerGameActionAsync(request,
                headers: ScTelemetryClient.AuthHeaders(_passphrase()), deadline: Deadline(), cancellationToken: ct).ConfigureAwait(false);
            var outcome = Map(response.Status);
            ReleaseHoldIfRefused(actionName, pressedAt, outcome);
            return Result(actionName, outcome, response.Message);
        }
        catch (Exception ex) when (Failure(ex, ct) is { } outcome)
        {
            ReleaseHoldIfRefused(actionName, pressedAt, outcome);
            return Result(actionName, outcome, null);
        }
    }

    /// <summary>
    /// The game said no press happened: drop the hold reservation so a corrected retry is not refused until the hold
    /// would have ended (the <see cref="MinRepeat"/> guard still applies). Ambiguous outcomes (a transport failure,
    /// <c>Failed</c>, no status) keep it, as the press may have happened.
    /// </summary>
    private void ReleaseHoldIfRefused(string actionName, long pressedAt, ScActionOutcome outcome)
    {
        if (outcome is not (ScActionOutcome.UnknownAction or ScActionOutcome.MapInactive or ScActionOutcome.RateLimited
            or ScActionOutcome.HoldNotAllowed or ScActionOutcome.Filtered or ScActionOutcome.ActionsDisabledInGame
            or ScActionOutcome.Unauthenticated or ScActionOutcome.LockedOut or ScActionOutcome.NoPassphraseInGame)) return;
        lock (_lock)
        {
            if (_recent.TryGetValue(actionName, out var entry) && entry.At == pressedAt) _recent[actionName] = (pressedAt, pressedAt);
        }
    }

    /// <summary>The outcome for a status the game returned.</summary>
    internal static ScActionOutcome Map(TriggerGameActionStatus status) => status switch
    {
        TriggerGameActionStatus.Ok => ScActionOutcome.Ok,
        TriggerGameActionStatus.UnknownAction => ScActionOutcome.UnknownAction,
        TriggerGameActionStatus.MapInactive => ScActionOutcome.MapInactive,
        TriggerGameActionStatus.RateLimited => ScActionOutcome.RateLimited,
        TriggerGameActionStatus.Failed => ScActionOutcome.Failed,
        TriggerGameActionStatus.HoldNotAllowed => ScActionOutcome.HoldNotAllowed,
        TriggerGameActionStatus.Filtered => ScActionOutcome.Filtered,
        _ => ScActionOutcome.Unspecified,
    };

    /// <summary>A sentence for the player about <paramref name="outcome"/>, with the game's message when it sent one.</summary>
    public static string Describe(ScActionOutcome outcome, string? gameMessage)
    {
        var text = outcome switch
        {
            ScActionOutcome.Ok => "Done.",
            ScActionOutcome.Unspecified => "The game answered without a result.",
            ScActionOutcome.UnknownAction => "The game does not know this action.",
            ScActionOutcome.MapInactive => "Not available where you are right now (for example, not in a seat that has it).",
            ScActionOutcome.RateLimited => "Too soon: wait a moment before pressing it again.",
            ScActionOutcome.Failed => "The game could not do it.",
            ScActionOutcome.HoldNotAllowed => "This action can't be held.",
            ScActionOutcome.Filtered => "The game is blocking it right now (menu, cutscene or incapacitated).",
            ScActionOutcome.NotListed => "The running game does not offer this action. Reload the list.",
            ScActionOutcome.ActionsDisabledInGame => "Turn on Game Telemetry Actions in the game under Options > Comms, FOIP, VR & Head Tracking.",
            ScActionOutcome.Unauthenticated => ScTelemetryPassphrase.Hint,
            ScActionOutcome.LockedOut => ScTelemetryClient.LockedOutText,
            ScActionOutcome.NoPassphraseInGame => ScTelemetryClient.NoPassphraseText,
            ScActionOutcome.Unreachable => "The game did not answer. Is it running with Game Telemetry on?",
            _ => outcome.ToString(),
        };
        return string.IsNullOrWhiteSpace(gameMessage) ? text : $"{text} ({gameMessage.Trim()})";
    }

    /// <summary>Releases the connection. Later calls answer <see cref="ScActionOutcome.Unreachable"/>.</summary>
    public void Dispose()
    {
        GrpcChannel? channel;
        lock (_lock)
        {
            _disposed = true;
            channel = _channel;
            _channel = null;
        }
        channel?.Dispose();
    }

    private static ScActionResult Result(string action, ScActionOutcome outcome, string? gameMessage)
        => new(action, outcome, Describe(outcome, gameMessage));

    private static DateTime Deadline() => DateTime.UtcNow + CallTimeout;

    private GameTelemetryService.GameTelemetryServiceClient Client()
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _channel ??= ScTelemetryProbe.CreateChannel(_host, _port);
            return new GameTelemetryService.GameTelemetryServiceClient(_channel);
        }
    }

    /// <summary>
    /// Sorts a failed call into an outcome; null for cancellation by <paramref name="ct"/> (rethrown). Drops the
    /// connection after a transport failure so the next call dials again.
    /// </summary>
    private ScActionOutcome? Failure(Exception ex, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return null;
        if (ex is RpcException rpc)
        {
            if (rpc.StatusCode == StatusCode.PermissionDenied) return ScActionOutcome.ActionsDisabledInGame;
            switch (ScTelemetryClient.Classify(rpc))
            {
                case ScTelemetryClient.Refusal.Unauthenticated: return ScActionOutcome.Unauthenticated;
                case ScTelemetryClient.Refusal.LockedOut: return ScActionOutcome.LockedOut;
                case ScTelemetryClient.Refusal.NoPassphraseInGame: return ScActionOutcome.NoPassphraseInGame;
            }
        }
        else if (ex is not (HttpRequestException or IOException or ObjectDisposedException)) return null;
        LibraryFaults.Report("Game actions: call", ex is RpcException failed ? ScTelemetryClient.Unwrap(failed) : ex);
        DropChannel();
        return ScActionOutcome.Unreachable;
    }

    private void DropChannel()
    {
        GrpcChannel? channel;
        lock (_lock)
        {
            channel = _channel;
            _channel = null;
        }
        channel?.Dispose();
    }
}

/// <summary>Readable labels for game action ids.</summary>
public static class ScActionNames
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.Ordinal)
    {
        ["v_lights"] = "Lights",
        ["v_toggle_landing_system"] = "Landing gear",
        ["v_toggle_all_doors"] = "Doors",
        ["v_toggle_all_doorlocks"] = "Door locks",
        ["v_vtol_toggle"] = "VTOL",
        ["v_power_toggle"] = "Power",
        ["v_power_toggle_shields"] = "Shields power",
        ["v_power_toggle_weapons"] = "Weapons power",
        ["v_power_toggle_thrusters"] = "Thrusters power",
    };

    /// <summary>
    /// A label for <paramref name="actionName"/>: a known name, else the id without its "v_"-style prefix, with
    /// spaces and a capital ("v_ifcs_toggle_esp" → "Ifcs toggle esp").
    /// </summary>
    public static string Display(string actionName)
    {
        if (string.IsNullOrWhiteSpace(actionName)) return "";
        if (Known.TryGetValue(actionName, out var known)) return known;
        var name = actionName.Length > 2 && actionName[1] == '_' ? actionName[2..] : actionName;
        name = name.Replace('_', ' ').Trim();
        return name.Length == 0 ? actionName : char.ToUpperInvariant(name[0]) + name[1..];
    }
}
