using Nexus.UI.Views;

namespace EDNexus.App.Views;

/// <summary>EDNexus's opt-in prompts, shown by the shared <see cref="ConsentWindow"/>.</summary>
public static class ConsentPrompts
{
    /// <summary>Crash &amp; error reports (<see cref="Nexus.Core.Settings.NexusSettings.CrashReportingEnabled"/>).</summary>
    public static ConsentPrompt CrashReports { get; } = new(
        "Help improve EDNexus",
        "Share anonymous crash reports?",
        "EDNexus can send anonymized crash and error reports so bugs get fixed faster. Reporting is off unless you turn it on, and you can change this any time in Settings.",
        "• App version, OS, and the error with its stack trace\n• A random install id (not linked to your commander or account)",
        "• Your commander name, systems, or journal contents\n• Your Windows/user name or file paths that contain it",
        "Enable reporting");

    /// <summary>Usage statistics (<see cref="Nexus.Core.Settings.NexusSettings.UsageStatsEnabled"/>).</summary>
    public static ConsentPrompt UsageStats { get; } = new(
        "Help improve EDNexus",
        "Share anonymous usage statistics?",
        "EDNexus can count which features are used, so effort goes where it matters. This is separate from crash reports, off unless you turn it on, and you can change it any time in Settings.",
        "• Which features are switched on or off (radio, Twitch, Discord, overlay and so on)\n• Counts such as radio plays, searches and route plots\n• App version and a random install id (not linked to your commander or account)",
        "• What you typed or searched for, your commander name, systems, or journal contents\n• Your Windows/user name or file paths that contain it",
        "Share statistics");
}
