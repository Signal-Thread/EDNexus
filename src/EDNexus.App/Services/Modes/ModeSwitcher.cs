using EDNexus.Core.Modes;

namespace EDNexus.App.Services.Modes;

/// <summary>What the <see cref="ModeSwitcher"/> drives: the dashboard's tabs.</summary>
public interface IModeSwitchTarget
{
    /// <summary>Id of the tab shown now.</summary>
    string ActiveWorkspaceId { get; }

    /// <summary>The tab of a mode, or null when it has none.</summary>
    string? FindModeTab(string modeId);

    /// <summary>Whether a tab still exists.</summary>
    bool Exists(string workspaceId);

    /// <summary>True while the commander is dragging a card or renaming a tab.</summary>
    bool IsInteracting { get; }

    /// <summary>Show a tab as an automatic switch (not remembered as the startup tab).</summary>
    void AutoSelect(string workspaceId);
}

/// <summary>
/// Decides when to switch tabs for activity modes, and when to switch back.
/// </summary>
/// <remarks>
/// The rules (spec §4): the highest-ranked active mode that is turned on, has a tab and is not snoozed
/// is shown. The tab the commander was on before the first automatic switch is remembered and
/// returned to when no mode is active any more. A tab the commander picks themselves always wins:
/// the return is cancelled and the mode that was showing is snoozed (its further signals don't pull
/// them back) until it goes inactive. A different mode can still switch. Nothing happens while the
/// commander is mid-drag or mid-rename; the decision waits for <see cref="OnInteractionEnded"/>.
/// Use from the UI thread.
/// </remarks>
public sealed class ModeSwitcher
{
    private readonly IModeSwitchTarget _target;
    private readonly Func<ModeSettings> _settings;
    private readonly HashSet<string> _snoozed = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<string> _ranked = Array.Empty<string>();
    private string? _returnTab;
    private string? _shownMode;
    private bool _deferred;

    /// <summary>Create a switcher for <paramref name="target"/>, reading settings on every decision.</summary>
    public ModeSwitcher(IModeSwitchTarget target, Func<ModeSettings> settings)
    {
        _target = target;
        _settings = settings;
    }

    /// <summary>The detector's ranked active modes changed.</summary>
    public void OnActiveModesChanged(IReadOnlyList<string> ranked)
    {
        _ranked = ranked;
        _snoozed.RemoveWhere(m => !ranked.Contains(m, StringComparer.OrdinalIgnoreCase));
        Decide();
    }

    /// <summary>The commander picked a tab themselves.</summary>
    public void OnUserSelected(string workspaceId)
    {
        _returnTab = null;
        // Leaving an automatic switch for a tab of their own: every mode going on now is set aside, not
        // just the one shown, so a lower mode that was already active can't pull them off it when the
        // top one lapses. A mode that starts later still switches.
        if (_shownMode is { } shown
            && !string.Equals(_target.FindModeTab(shown), workspaceId, StringComparison.OrdinalIgnoreCase))
            _snoozed.UnionWith(_ranked);
        _shownMode = null;
    }

    /// <summary>A tab was deleted: forget the pending return so it can't pull the commander off where they landed.</summary>
    public void OnTabDeleted()
    {
        _returnTab = null;
        _shownMode = null;
    }

    /// <summary>A drag or rename finished: apply any decision that waited for it.</summary>
    public void OnInteractionEnded()
    {
        if (_deferred) Decide();
    }

    private void Decide()
    {
        var settings = _settings();
        if (!settings.Enabled || !settings.AutoSwitch) { _deferred = false; return; }
        if (_target.IsInteracting) { _deferred = true; return; }
        _deferred = false;

        var mode = _ranked.FirstOrDefault(m => settings.IsModeOn(m) && !_snoozed.Contains(m) && _target.FindModeTab(m) is not null);
        if (mode is not null)
        {
            var tab = _target.FindModeTab(mode)!;
            if (string.Equals(_target.ActiveWorkspaceId, tab, StringComparison.OrdinalIgnoreCase))
            {
                // Already there: by our own earlier switch (keep the return), or by hand (record none).
                if (_shownMode is null) _returnTab = null;
                else _shownMode = mode;
                return;
            }

            if (_shownMode is null && _returnTab is null) _returnTab = _target.ActiveWorkspaceId;
            _target.AutoSelect(tab);
            _shownMode = mode;
            return;
        }

        if (_shownMode is null) return;
        if (_returnTab is { } back && _target.Exists(back)) _target.AutoSelect(back);
        _returnTab = null;
        _shownMode = null;
    }
}
