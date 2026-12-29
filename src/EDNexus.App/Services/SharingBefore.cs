using EDNexus.Core.Settings;

namespace EDNexus.App.Services;

/// <summary>
/// What was being shared before a Save. If the Save cannot be written, <see cref="TurnOffNew"/> takes back
/// what it switched on: consent that was never stored must not send anything. What it switched off stays off.
/// </summary>
internal sealed class SharingBefore(AppSettings s)
{
    private readonly bool? _crashReports = s.CrashReportingEnabled;
    private readonly bool? _usageStats = s.UsageStatsEnabled;
    private readonly bool _eddn = s.Reporting.Eddn.Enabled;
    private readonly bool _inara = s.Reporting.Inara.Enabled;
    private readonly bool _projectLookup = s.Colonisation.SharedProjectLookup;
    private readonly bool _deliveries = s.Colonisation.ShareDeliveries;
    private readonly bool _carrierCargo = s.Colonisation.ShareCarrierCargo;
    private readonly bool _eliteBgs = s.EliteBgs.Enabled;
    private readonly bool _bodyLookup = s.Exploration.LookupSystemBodies;
    private readonly bool _discord = s.Discord.Enabled;
    private readonly bool _discordSystem = s.Discord.ShowSystem;
    private readonly bool _discordCommander = s.Discord.ShowCommander;
    private readonly bool _discordEarnings = s.Discord.ShowSessionEarnings;
    private readonly bool _twitchCard = s.Twitch.StreamCardEnabled;
    private readonly TwitchCardSections _sections = s.Twitch.Card;   // replaced, never edited, by a Save

    /// <summary>Switches off in <paramref name="now"/> whatever is on that was not on before.</summary>
    public void TurnOffNew(AppSettings now)
    {
        // Back to what it was rather than to "no": a question never answered stays unanswered.
        if (now.CrashReportingEnabled == true) now.CrashReportingEnabled = _crashReports;
        if (now.UsageStatsEnabled == true) now.UsageStatsEnabled = _usageStats;
        now.Reporting.Eddn.Enabled &= _eddn;
        now.Reporting.Inara.Enabled &= _inara;
        now.Colonisation.SharedProjectLookup &= _projectLookup;
        now.Colonisation.ShareDeliveries &= _deliveries;
        now.Colonisation.ShareCarrierCargo &= _carrierCargo;
        now.EliteBgs.Enabled &= _eliteBgs;
        now.Exploration.LookupSystemBodies &= _bodyLookup;
        now.Discord.Enabled &= _discord;
        now.Discord.ShowSystem &= _discordSystem;
        now.Discord.ShowCommander &= _discordCommander;
        now.Discord.ShowSessionEarnings &= _discordEarnings;
        now.Twitch.StreamCardEnabled &= _twitchCard;
        var card = now.Twitch.Card;
        now.Twitch.Card = new TwitchCardSections
        {
            Commander = card.Commander && _sections.Commander,
            Credits = card.Credits && _sections.Credits,
            Ship = card.Ship && _sections.Ship,
            Location = card.Location && _sections.Location,
            Carrier = card.Carrier && _sections.Carrier,
            Exobiology = card.Exobiology && _sections.Exobiology,
            Mining = card.Mining && _sections.Mining,
            Missions = card.Missions && _sections.Missions,
            Cargo = card.Cargo && _sections.Cargo,
            SessionEarnings = card.SessionEarnings && _sections.SessionEarnings,
        };
    }
}
