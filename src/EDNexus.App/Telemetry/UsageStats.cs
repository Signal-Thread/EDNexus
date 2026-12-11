using Sentry;

namespace EDNexus.App.Telemetry;

/// <summary>
/// Names of every usage metric EDNexus sends, so the full list is reviewable in one place (and
/// matches the README). Attribute keys are lower_snake_case; values are feature ids, station ids
/// and outcomes, never commander, system or journal data.
/// </summary>
public static class UsageMetrics
{
    /// <summary>Counter, once per launch. One <c>feature.&lt;id&gt;</c> boolean attribute per entry in <see cref="FeatureStates"/>.</summary>
    public const string AppLaunch = "app.launch";

    /// <summary>Counter, when a feature is switched on or off in Settings. Attributes: <c>feature</c>, <c>enabled</c>.</summary>
    public const string FeatureToggled = "settings.feature_toggled";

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

/// <summary>
/// Opt-in, anonymous usage statistics, sent as Sentry metrics through the SDK that
/// <see cref="CrashReporting"/> owns. Every call is a no-op unless the commander has opted in to
/// usage statistics, the SDK is running, and developer mode is off (simulated activity is not usage).
/// </summary>
public sealed class UsageStats
{
    /// <summary>One metric to send: its kind, name, value, unit (distributions only) and attributes.</summary>
    public readonly record struct Metric(
        string Kind, string Name, double Value, MeasurementUnit? Unit, IReadOnlyList<KeyValuePair<string, object>> Attributes);

    private readonly Func<bool> _enabled;
    private readonly Action<Metric> _send;

    /// <summary>Production wiring: send through the live Sentry SDK while <paramref name="enabled"/> says so.</summary>
    public UsageStats(Func<bool> enabled) : this(enabled, SendToSentry) { }

    /// <summary>Test seam: <paramref name="send"/> receives every metric that passes the consent check.</summary>
    internal UsageStats(Func<bool> enabled, Action<Metric> send)
    {
        _enabled = enabled;
        _send = send;
    }

    /// <summary>Increment the counter <paramref name="name"/> by one.</summary>
    public void Count(string name, params (string Key, object Value)[] attributes)
        => Emit(new Metric("counter", name, 1, null, ToAttributes(attributes)));

    /// <summary>Record one value of the distribution <paramref name="name"/>.</summary>
    public void Distribution(string name, double value, MeasurementUnit unit, params (string Key, object Value)[] attributes)
        => Emit(new Metric("distribution", name, value, unit, ToAttributes(attributes)));

    /// <summary>Report the state of every tracked feature at launch.</summary>
    public void ReportLaunch(IReadOnlyDictionary<string, bool> features)
        => Emit(new Metric("counter", UsageMetrics.AppLaunch, 1, null,
            features.Select(f => new KeyValuePair<string, object>("feature." + f.Key, f.Value)).ToList()));

    /// <summary>Report each feature whose on/off state differs between two <see cref="FeatureStates"/> captures.</summary>
    public void ReportChanges(IReadOnlyDictionary<string, bool> before, IReadOnlyDictionary<string, bool> after)
    {
        foreach (var (feature, enabled) in after)
        {
            if (before.TryGetValue(feature, out var was) && was == enabled) continue;
            Count(UsageMetrics.FeatureToggled, ("feature", feature), ("enabled", enabled));
        }
    }

    private void Emit(Metric metric)
    {
        try
        {
            if (!_enabled()) return;
            _send(metric);
        }
        catch (Exception ex)
        {
            // Statistics must never break the feature being counted.
            System.Diagnostics.Trace.TraceWarning($"Usage statistics: could not record {metric.Name}: {ex.Message}");
        }
    }

    private static List<KeyValuePair<string, object>> ToAttributes((string Key, object Value)[] attributes)
        => attributes.Select(a => new KeyValuePair<string, object>(a.Key, a.Value)).ToList();

    private static void SendToSentry(Metric m)
    {
        switch (m.Kind)
        {
            case "distribution":
                SentrySdk.Metrics.EmitDistribution(m.Name, m.Value, m.Unit ?? MeasurementUnit.None, m.Attributes, null);
                break;
            default:
                SentrySdk.Metrics.EmitCounter(m.Name, (long)m.Value, m.Attributes, null);
                break;
        }
    }
}
