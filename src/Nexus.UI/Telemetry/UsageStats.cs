using Nexus.Core.Telemetry;
using Sentry;

namespace Nexus.UI.Telemetry;

/// <summary>
/// Opt-in, anonymous usage statistics, sent as Sentry metrics through the SDK that
/// <see cref="CrashReporter"/> owns. Every call is a no-op unless the app says statistics may be sent: the user has
/// opted in to them, the SDK is running, and developer mode is off (simulated activity is not usage). Each app lists
/// the metrics it sends in its own <c>UsageMetrics</c> and its features in its own <c>FeatureStates</c>.
/// </summary>
public sealed class UsageStats
{
    /// <summary>Counter, once per launch. One <c>feature.&lt;id&gt;</c> boolean attribute per tracked feature.</summary>
    public const string AppLaunch = "app.launch";

    /// <summary>Counter, when a feature is switched on or off in Settings. Attributes: <c>feature</c>, <c>enabled</c>.</summary>
    public const string FeatureToggled = "settings.feature_toggled";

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
        => Emit(new Metric("counter", AppLaunch, 1, null,
            features.Select(f => new KeyValuePair<string, object>("feature." + f.Key, f.Value)).ToList()));

    /// <summary>Report each feature whose on/off state differs between two <c>FeatureStates</c> captures.</summary>
    public void ReportChanges(IReadOnlyDictionary<string, bool> before, IReadOnlyDictionary<string, bool> after)
    {
        foreach (var (feature, enabled) in after)
        {
            if (before.TryGetValue(feature, out var was) && was == enabled) continue;
            Count(FeatureToggled, ("feature", feature), ("enabled", enabled));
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
            Failures.Report("Usage statistics: record", ex);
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
