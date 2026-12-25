using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

/// <summary>
/// The Action pad card (#383): buttons, picked by the player from the actions the running game allows, that
/// press game actions through the official TriggerGameAction RPC. Off by default
/// (<see cref="OrbitOSSettings.GameActionsEnabled"/>).
/// </summary>
/// <remarks>
/// Developer Terms §4: an action is sent only from <see cref="PressActionAsync"/>, the command behind a button
/// the player clicks. Telemetry only updates what the buttons <i>show</i> (<see cref="ShowActions"/>); nothing on
/// the refresh tick, an alert or a timer ever presses anything. <c>GameActionsGuardTests</c> keeps it that way.
/// </remarks>
public sealed partial class StarCitizenViewModel
{
    /// <summary>Creates the action client; tests swap it. Null: the real game client (or the sample in developer mode).</summary>
    internal Func<IScGameActions>? GameActionsFactory { get; set; }

    private IScGameActions? _gameActions;
    private bool _gameActionsDev;
    private bool _actionListAsked;
    /// <summary>The running game's list was read on this connection (it may be empty).</summary>
    private bool _actionListLoaded;
    private Task? _actionListTask;
    /// <summary>Bumped by <see cref="StopActions"/>: a list request from an earlier client is not applied.</summary>
    private int _actionsGeneration;
    private int _actionListGeneration;
    private Dictionary<string, ScTriggerableAction> _triggerable = new(StringComparer.Ordinal);

    /// <summary>The Action pad is turned on in Settings (mirrors <see cref="OrbitOSSettings.GameActionsEnabled"/>).</summary>
    [ObservableProperty] private bool _actionsEnabled;

    /// <summary>Showing the list of allowed actions with a checkbox each, to pick the pad's buttons.</summary>
    [ObservableProperty] private bool _isEditingPad;

    /// <summary>The last action result or list problem, for the status line under the buttons.</summary>
    [ObservableProperty] private string _actionStatus =
        "Pick buttons with Edit. Needs Game Telemetry Actions on in the game (Options > Comms, FOIP, VR & Head Tracking).";

    /// <summary>The buttons on the pad, in the player's order.</summary>
    public ObservableCollection<ScActionButton> PadButtons { get; } = new();

    /// <summary>Every action the running game allows, with whether it is on the pad (shown while editing).</summary>
    public ObservableCollection<ScActionChoice> ActionChoices { get; } = new();

    /// <summary>Whether the setting is on; read live so the card appears as soon as Settings is saved.</summary>
    internal bool GameActionsAllowed => _settings().GameActionsEnabled;

    partial void OnActionsEnabledChanged(bool value)
    {
        foreach (var card in _allCards) card.RefreshApplicable();
        if (!value) StopActions();
    }

    /// <summary>
    /// Refresh tick (UI thread): mirror vehicle state onto the buttons and load the allowed-action list once per
    /// connection. Display only: it never presses an action.
    /// </summary>
    private void ShowActions(ScTelemetrySnapshot? snap)
    {
        ActionsEnabled = GameActionsAllowed;
        if (!ActionsEnabled) return;
        if (_gameActions is not null && _gameActionsDev != _runningDev) StopActions();

        var connected = _runningDev || _telemetry?.Status == ScTelemetryStatus.Connected;
        if (!connected)
        {
            // The next connection may be another game run: forget this one's list and client, and ask again.
            if (_gameActions is not null || _actionListLoaded) StopActions();
            _actionListAsked = false;
        }
        else if (!_actionListAsked)
        {
            _actionListAsked = true;
            LoadActionListAsync().Forget("Game actions: list");
        }

        SyncPadButtons();
        foreach (var button in PadButtons)
        {
            var state = ScActionMirror.For(button.Name, snap);
            button.StateText = state?.Text ?? "";
            button.IsOn = state?.IsOn;
        }
    }

    /// <summary>Card button: read the allowed actions from the game again.</summary>
    [RelayCommand]
    private Task ReloadActionsAsync() => LoadActionListAsync();

    /// <summary>Card button: show or hide the picker.</summary>
    [RelayCommand]
    private void ToggleEditPad() => IsEditingPad = !IsEditingPad;

    /// <summary>
    /// A pad button was clicked: press its action once. The only place in the app that sends a game action, so it
    /// runs only on a deliberate player input.
    /// </summary>
    [RelayCommand]
    private async Task PressActionAsync(ScActionButton? button)
    {
        // The live setting, not the last refresh's copy: a click right after turning it off sends nothing.
        if (button is null || !GameActionsAllowed) return;
        if (!_actionListLoaded) await LoadActionListAsync().ConfigureAwait(true);
        if (!GameActionsAllowed || !_actionListLoaded) return; // turned off meanwhile, or the list could not be read (the status line says why)
        if (!_triggerable.ContainsKey(button.Name))
        {
            ActionStatus = $"{button.Label}: the running game does not offer this action. Reload the list.";
            return;
        }
        var result = await EnsureGameActions().TriggerAsync(button.Name).ConfigureAwait(true);
        ActionStatus = $"{DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}  {button.Label}: {result.Message}";
    }

    private async Task LoadActionListAsync()
    {
        if (_actionListTask is { IsCompleted: false } running && _actionListGeneration == _actionsGeneration)
        {
            await running.ConfigureAwait(true);
            return;
        }
        var task = FetchAndApplyActionListAsync();
        _actionListTask = task;
        await task.ConfigureAwait(true);
    }

    private async Task FetchAndApplyActionListAsync()
    {
        var generation = _actionListGeneration = _actionsGeneration;
        var list = await EnsureGameActions().ListAsync().ConfigureAwait(true);
        if (generation != _actionsGeneration) return; // the client was dropped meanwhile; its answer is stale
        if (list.Outcome != ScActionOutcome.Ok)
        {
            ActionStatus = "Could not read the game's actions: " + list.Message;
            _actionListLoaded = false;
            _triggerable = new Dictionary<string, ScTriggerableAction>(StringComparer.Ordinal);
            SyncPadButtons();
            return;
        }
        _actionListLoaded = true;
        _triggerable = list.Actions.ToDictionary(a => a.Name, StringComparer.Ordinal);
        SyncChoices(list.Actions);
        SyncPadButtons();
        ActionStatus = list.Actions.Count == 0
            ? "The game allows no actions right now."
            : $"The game allows {list.Actions.Count} actions." + (PadButtons.Count == 0 ? " Press Edit to put some on the pad." : "");
    }

    private IScGameActions EnsureGameActions()
    {
        if (_gameActions is not null) return _gameActions;
        _gameActionsDev = _runningDev;
        _gameActions = GameActionsFactory?.Invoke()
            ?? (_runningDev
                ? new ScSampleGameActions()
                : new ScGameActions(ScTelemetryProbe.DefaultHost, _telemetry is not null ? _telemetryPort : TelemetryPortFor(_settings()), ResolvePassphrase));
        return _gameActions;
    }

    /// <summary>Drops the action client and what it returned (setting turned off, dashboard stopped, mode switched).</summary>
    private void StopActions()
    {
        (_gameActions as IDisposable)?.Dispose();
        _gameActions = null;
        _actionsGeneration++;
        _actionListAsked = false;
        _actionListLoaded = false;
        _triggerable = new Dictionary<string, ScTriggerableAction>(StringComparer.Ordinal);
        ActionChoices.Clear();
        SyncPadButtons();
    }

    private void SyncChoices(IReadOnlyList<ScTriggerableAction> actions)
    {
        var pinned = _settings().ActionPad.ToHashSet(StringComparer.Ordinal);
        ActionChoices.Clear();
        foreach (var a in actions.OrderBy(a => a.Category, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase))
            ActionChoices.Add(new ScActionChoice(a, pinned.Contains(a.Name), OnPinChanged));
    }

    private void OnPinChanged(ScActionChoice choice)
    {
        var pad = _settings().ActionPad;
        pad.RemoveAll(n => n == choice.Name);
        if (choice.IsPinned) pad.Add(choice.Name);
        _saveSettings?.Invoke();
        SyncPadButtons();
    }

    /// <summary>One button per saved action id, in order; an id the running game does not list is shown unavailable.</summary>
    private void SyncPadButtons()
    {
        var names = _settings().ActionPad;
        if (!PadButtons.Select(b => b.Name).SequenceEqual(names, StringComparer.Ordinal))
        {
            var existing = PadButtons.ToDictionary(b => b.Name, StringComparer.Ordinal);
            PadButtons.Clear();
            foreach (var name in names.Distinct(StringComparer.Ordinal))
                PadButtons.Add(existing.TryGetValue(name, out var b) ? b : new ScActionButton(name));
        }
        foreach (var b in PadButtons)
            b.IsAvailable = !_actionListLoaded || _triggerable.ContainsKey(b.Name); // before a list: pressing loads it
    }
}

/// <summary>One button on the Action pad.</summary>
public sealed partial class ScActionButton(string name) : ObservableObject
{
    /// <summary>The game action id.</summary>
    public string Name { get; } = name;

    /// <summary>The button text.</summary>
    public string Label { get; } = ScActionNames.Display(name);

    /// <summary>The state the action toggles, mirrored from telemetry ("On", "Deployed"...), or "".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasState))]
    private string _stateText = "";

    /// <summary>True when there is a mirrored state to show.</summary>
    public bool HasState => StateText.Length > 0;

    /// <summary>True/false when the mirrored state is on/off; null when unknown or not a plain toggle.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLit))]
    private bool? _isOn;

    /// <summary>True while the mirrored state is on (lights the button's indicator).</summary>
    public bool IsLit => IsOn == true;

    /// <summary>False when the running game's list does not have this action (another game version).</summary>
    [ObservableProperty] private bool _isAvailable = true;
}

/// <summary>One allowed action in the Action pad's picker.</summary>
public sealed partial class ScActionChoice : ObservableObject
{
    private readonly Action<ScActionChoice> _changed;

    internal ScActionChoice(ScTriggerableAction action, bool pinned, Action<ScActionChoice> changed)
    {
        Name = action.Name;
        Label = action.DisplayName;
        Detail = action.Category.Length > 0 ? $"{action.Category} · {action.Name}" : action.Name;
        _isPinned = pinned;
        _changed = changed;
    }

    /// <summary>The game action id.</summary>
    public string Name { get; }

    /// <summary>Readable label.</summary>
    public string Label { get; }

    /// <summary>Category and raw id, for the picker's second line.</summary>
    public string Detail { get; }

    /// <summary>On the pad.</summary>
    [ObservableProperty] private bool _isPinned;

    partial void OnIsPinnedChanged(bool value) => _changed(this);
}

/// <summary>Buttons that press game actions the player picked; only while the Action pad setting is on.</summary>
public sealed class ScActionPadCard(StarCitizenViewModel sc)
    : ScCardViewModel(sc, "sc.actions", Resources.StarCitizenStrings.CardActions,
        s => [s.ActionStatus], applies: s => s.GameActionsAllowed);
