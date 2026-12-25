using OrbitOS.App.Telemetry;
using Nexus.UI.Telemetry;
using Nexus.UI.Views;

namespace OrbitOS.App.Views;

/// <summary>
/// OrbitOS's feedback form, shown by the shared <see cref="FeedbackWindow"/>.
/// The Star Citizen Developer Terms (section 5) keep telemetry on the player's device, so nothing from the game is attached.
/// </summary>
public static class FeedbackPrompt
{
    internal const string NeverSent = "your logs, telemetry, Game.log, RSI handle, an install id or anything else, unless you write it yourself";

    /// <summary>A new form, not yet shown.</summary>
    public static FeedbackWindow Create()
        => new(new FeedbackSender(OrbitOSApp.Identity, typeof(CrashReporting).Assembly), NeverSent);
}
