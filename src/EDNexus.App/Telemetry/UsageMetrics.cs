using Nexus.UI.Telemetry;

namespace EDNexus.App.Telemetry;

/// <summary>
/// Names of every usage metric EDNexus sends, so the full list is reviewable in one place (and
/// matches the README). Attribute keys are lower_snake_case; values are feature ids, station ids
/// and outcomes, never commander, system or journal data.
/// </summary>
public static class UsageMetrics
{
    /// <summary>Counter, once per launch. One <c>feature.&lt;id&gt;</c> boolean attribute per entry in <see cref="FeatureStates"/>.</summary>
    public const string AppLaunch = UsageStats.AppLaunch;

    /// <summary>Counter, when a feature is switched on or off in Settings. Attributes: <c>feature</c>, <c>enabled</c>.</summary>
    public const string FeatureToggled = UsageStats.FeatureToggled;

    /// <summary>Counter, each time the radio starts playing a station. Attribute: <c>station</c>.</summary>
    public const string RadioPlayStarted = "radio.play_started";

    /// <summary>Distribution (seconds), how long the radio played before it stopped or changed station. Attribute: <c>station</c>.</summary>
    public const string RadioListenDuration = "radio.listen_duration";

    /// <summary>Counter, a Twitch sign-in attempt finished. Attribute: <c>result</c> (success, denied, timeout, cancelled, failed).</summary>
    public const string TwitchSignIn = "twitch.sign_in";

    /// <summary>Counter, the commander signed out of Twitch.</summary>
    public const string TwitchSignOut = "twitch.sign_out";

    /// <summary>Counter, the Route card plotted a route. Attribute: <c>mode</c> (the plotter mode).</summary>
    public const string RoutePlotted = "route.plotted";

    /// <summary>Counter, a Nearest Services search was run. Attribute: <c>service</c> (the service id).</summary>
    public const string ServicesSearch = "services.search";

    /// <summary>Counter, a Trade card commodity search was run. Attribute: <c>mode</c> (Buy or Sell).</summary>
    public const string TradeSearch = "trade.search";

    /// <summary>Counter, a Trade card route was plotted. No attributes.</summary>
    public const string TradeRoute = "trade.route";

    /// <summary>Counter, the Settings window was opened.</summary>
    public const string SettingsOpened = "settings.opened";
}
