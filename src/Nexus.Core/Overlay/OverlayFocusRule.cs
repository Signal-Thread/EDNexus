namespace Nexus.Core.Overlay;

/// <summary>
/// When an in-game overlay should actually be on screen. An overlay is a topmost window, so left on all the
/// time it sits over every other app, including other overlays. By default it is shown only while the game
/// (one of the given process names) or the app itself (so a settings preview works) is the app in front.
/// Pure so the rule can be tested without a window.
/// </summary>
public static class OverlayFocusRule
{
    /// <summary>Whether the overlay window should be visible right now.</summary>
    /// <param name="wanted">The player has the overlay switched on.</param>
    /// <param name="onlyWhenGameFocused">The "only while the game is in front" setting.</param>
    /// <param name="foregroundProcess">
    /// Name of the process that owns the foreground window, or null when it cannot be determined. Unknown
    /// fails open (visible), so a detection problem never leaves the overlay permanently hidden.
    /// </param>
    /// <param name="ownProcess">The app's own process name.</param>
    /// <param name="gameProcessNames">The game client's process names, with or without <c>.exe</c>.</param>
    public static bool ShouldShow(bool wanted, bool onlyWhenGameFocused, string? foregroundProcess, string? ownProcess,
        IReadOnlyList<string> gameProcessNames)
    {
        ArgumentNullException.ThrowIfNull(gameProcessNames);
        if (!wanted) return false;
        if (!onlyWhenGameFocused) return true;
        if (string.IsNullOrWhiteSpace(foregroundProcess)) return true;

        var name = Normalise(foregroundProcess);
        if (ownProcess is not null && string.Equals(name, Normalise(ownProcess), StringComparison.OrdinalIgnoreCase))
            return true;

        foreach (var game in gameProcessNames)
        {
            if (string.Equals(name, Normalise(game), StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private static string Normalise(string processName)
        => processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? processName[..^4] : processName;
}
