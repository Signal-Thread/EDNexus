using Nexus.UI.Views;

namespace OrbitOS.App.Views;

/// <summary>OrbitOS's opt-in prompts, shown by the shared <see cref="ConsentWindow"/>.</summary>
public static class ConsentPrompts
{
    /// <summary>
    /// The first-run prompt (#371): what OrbitOS reads and that it stays on this PC, then the first of the
    /// transfers it can make on its own, online lookups (<see cref="Settings.OrbitOSSettings.UseCommunityData"/>, off unless
    /// turned on here or in Settings).
    /// </summary>
    public static ConsentPrompt CommunityData { get; } = new(
        "Welcome to OrbitOS",
        "Look up ship specs and trade prices online?",
        Resources.StarCitizenStrings.ModeDisclosure,
        "• The ship's class name (for example DRAK_Cutlass_Black) to the Star Citizen Wiki API when you board a ship\n• A plain download of UEX Corp's prices, terminals and commodities when you press Find trade routes",
        "• Your position, aUEC balance or RSI handle\n• Your telemetry, Game.log or anything about your PC",
        "Turn on lookups");

    /// <summary>Crash &amp; error reports (<see cref="Nexus.Core.Settings.NexusSettings.CrashReportingEnabled"/>).</summary>
    public static ConsentPrompt CrashReports { get; } = new(
        "Help improve OrbitOS",
        "Share anonymous crash reports?",
        "OrbitOS can send anonymous crash and error reports to Sentry so bugs get fixed faster. Reporting is off unless you turn it on, and you can change this any time in Settings.",
        "• App version, OS, basic PC details (memory, language, time zone)\n• The type of error, where in OrbitOS's code it happened and which part failed\n• A random install id (not linked to your RSI account)",
        "• Your telemetry, telemetry passphrase, Game.log or RSI handle\n• The text of the error message, which stays in the log on this PC\n• Your Windows/user name or file paths that contain it",
        "Enable reporting");

    /// <summary>Usage statistics (<see cref="Nexus.Core.Settings.NexusSettings.UsageStatsEnabled"/>).</summary>
    public static ConsentPrompt UsageStats { get; } = new(
        "Help improve OrbitOS",
        "Share anonymous usage statistics?",
        "OrbitOS can count which of its own features are used, so effort goes where it matters. This is separate from crash reports, off unless you turn it on, and you can change it any time in Settings.",
        "• Which OrbitOS features are switched on or off (overlay, voice, Discord, online lookups and so on)\n• Counts of trade route searches, price downloads and opening Settings\n• App version",
        "• Anything from the game: your telemetry, Game.log, ship, location, balance or RSI handle\n• What you typed or picked\n• An install id or anything else that says which player this is\n• Your Windows/user name or file paths that contain it",
        "Share statistics");
}
