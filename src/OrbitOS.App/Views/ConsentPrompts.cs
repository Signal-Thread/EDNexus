using Nexus.UI.Views;

namespace OrbitOS.App.Views;

/// <summary>OrbitOS's opt-in prompts, shown by the shared <see cref="ConsentWindow"/>.</summary>
public static class ConsentPrompts
{
    /// <summary>
    /// The first-run prompt (#371): what OrbitOS reads and that it stays on this PC, then the one transfer it
    /// can make on its own, online lookups (<see cref="Settings.OrbitOSSettings.UseCommunityData"/>, off unless
    /// turned on here or in Settings).
    /// </summary>
    public static ConsentPrompt CommunityData { get; } = new(
        "Welcome to OrbitOS",
        "Look up ship specs and trade prices online?",
        Resources.StarCitizenStrings.ModeDisclosure,
        "• The ship's class name (for example DRAK_Cutlass_Black) to the Star Citizen Wiki API when you board a ship\n• A plain download of UEX Corp's prices, terminals and commodities when you press Find trade routes",
        "• Your position, aUEC balance or RSI handle\n• Your telemetry, Game.log or anything about your PC",
        "Turn on lookups");
}
