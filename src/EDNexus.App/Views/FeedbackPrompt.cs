using EDNexus.Core;
using EDNexus.App.Telemetry;
using Nexus.UI.Telemetry;
using Nexus.UI.Views;

namespace EDNexus.App.Views;

/// <summary>
/// EDNexus's feedback form, shown by the shared <see cref="FeedbackWindow"/>.
/// </summary>
public static class FeedbackPrompt
{
    internal const string NeverSent = "your logs, commander name, journal, an install id or anything else, unless you write it yourself";

    /// <summary>A new form, not yet shown.</summary>
    public static FeedbackWindow Create()
        => new(new FeedbackSender(EDNexusApp.Identity, typeof(CrashReporting).Assembly), NeverSent);
}
