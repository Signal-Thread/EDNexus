using Nexus.UI.Telemetry;

namespace OrbitOS.App.Telemetry;

/// <summary>
/// Names of every usage metric OrbitOS sends, so the full list is reviewable in one place (and matches
/// docs/ORBITOS.md). Only what the player does in OrbitOS itself is counted, when they do it: the Star Citizen
/// Developer Terms (section 5) keep telemetry on the player's device, so nothing read from the game may be sent,
/// decide an attribute or trigger a count. The SDK attaches no install id to metrics, and the consent prompt says so.
/// </summary>
public static class UsageMetrics
{
    /// <summary>Counter, once per launch. One <c>feature.&lt;id&gt;</c> boolean attribute per entry in <see cref="FeatureStates"/>.</summary>
    public const string AppLaunch = UsageStats.AppLaunch;

    /// <summary>Counter, when a feature is switched on or off in Settings. Attributes: <c>feature</c>, <c>enabled</c>.</summary>
    public const string FeatureToggled = UsageStats.FeatureToggled;

    /// <summary>Counter, the Settings window was opened.</summary>
    public const string SettingsOpened = "settings.opened";

    /// <summary>Counter, Find trade routes was pressed and ran. No attributes.</summary>
    public const string TradeRoute = "trade.route";

    /// <summary>Counter, Get prices was pressed and ran. Attribute: <c>card</c> (mining or salvage).</summary>
    public const string MarketPrices = "market.prices";
}
