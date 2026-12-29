using EDNexus.Core.Settings;
using EDNexus.Core.Twitch;
using Nexus.Core.Settings;

namespace EDNexus.App.Services;

/// <summary>One overlay widget's row in the Settings window.</summary>
public sealed record OverlayWidgetChoice(string Id, bool Enabled, double Scale);

/// <summary>A field of <see cref="SettingsDraft"/> that can hold something that must not be saved.</summary>
public enum SettingsField
{
    MiningThreshold,
    RavenApiKey,
    TwitchEbsBaseUrl,
}

/// <summary>Why a <see cref="SettingsDraft"/> cannot be saved, and which field to fix.</summary>
public sealed record SettingsDraftError(SettingsField Field, string Message);

/// <summary>
/// What the Settings window's controls say when Save is pressed, as plain values: no controls, nothing
/// applied yet. <see cref="SettingsSaver"/> validates and saves it.
/// </summary>
public sealed record SettingsDraft
{
    /// <summary>Crash-report consent. Null: never answered and not opted in now, which is not a refusal, so it stays unanswered.</summary>
    public required bool? CrashReporting { get; init; }

    /// <summary>Usage-statistics consent; null as for <see cref="CrashReporting"/>.</summary>
    public required bool? UsageStats { get; init; }

    public required bool Eddn { get; init; }
    public required bool Inara { get; init; }
    public required string InaraApiKey { get; init; }

    public required bool SystemBodyLookup { get; init; }
    public required bool EliteBgs { get; init; }
    public required bool SharedProjectLookup { get; init; }

    /// <summary>Report deliveries to Raven Colonial. Only counts with <see cref="SharedProjectLookup"/> on.</summary>
    public required bool ShareDeliveries { get; init; }

    public required bool ShareCarrierCargo { get; init; }
    public required string RavenApiKey { get; init; }

    public required bool TwitchCard { get; init; }
    public required TwitchCardSections TwitchSections { get; init; }

    /// <summary>The EBS address as typed; blank is the hosted default.</summary>
    public required string TwitchEbsBaseUrl { get; init; }

    public required bool Discord { get; init; }
    public required bool DiscordShowSystem { get; init; }
    public required bool DiscordShowCommander { get; init; }
    public required bool DiscordShowEarnings { get; init; }

    public required bool AutoDownloadUpdates { get; init; }
    public required bool CloseWhenGameExits { get; init; }
    public required bool KeybindBackup { get; init; }

    /// <summary>The keybind backup folder as typed; blank is the default OneDrive folder.</summary>
    public required string? KeybindBackupFolder { get; init; }

    /// <summary>The "worth mining" threshold as typed; blank switches the highlight off.</summary>
    public required string? MiningThreshold { get; init; }

    public required bool AnnounceMiningSpots { get; init; }

    /// <summary>Ground target arrival radius in metres; null keeps the saved one.</summary>
    public required int? GroundTargetRadius { get; init; }

    public required bool Overlay { get; init; }
    public required bool OverlayOnlyWhenGameFocused { get; init; }
    public required bool OverlayAlwaysVisible { get; init; }
    public required int OverlayShowSeconds { get; init; }
    public required double OverlayBackgroundOpacity { get; init; }
    public required bool OverlayCreditsPerHour { get; init; }
    public required IReadOnlyList<OverlayWidgetChoice> OverlayWidgets { get; init; }

    public required bool Voice { get; init; }

    /// <summary>Who speaks and how loud; what is spoken is <see cref="Voice"/> and <see cref="DisabledCallouts"/>.</summary>
    public required VoiceSettings VoiceChoice { get; init; }

    /// <summary>The <c>VoiceCalloutKind</c> names switched off.</summary>
    public required IReadOnlyList<string> DisabledCallouts { get; init; }

    /// <summary>The radio switch; null when the commander did not change it, so the player is left alone.</summary>
    public required bool? Radio { get; init; }

    /// <summary>Developer mode. Runtime-only: applied after the save, never written.</summary>
    public required bool DeveloperMode { get; init; }

    /// <summary>Checks everything that can be wrong. Null when the draft can be saved.</summary>
    /// <param name="miningThreshold"><see cref="MiningThreshold"/> in credits.</param>
    public SettingsDraftError? Validate(out int miningThreshold)
    {
        if (!CreditsInput.TryParse(MiningThreshold, out miningThreshold))
            return new(SettingsField.MiningThreshold,
                "Minimum mining value must be a whole number of credits (for example 50000), or blank to turn the highlight off.");

        // Sharing carrier cargo cannot be on without a key to send it with, and a key that could not go in
        // a header is certainly not one: say so here rather than save an opt-in that can never send.
        if (ShareCarrierCargo && !ColonisationSettings.IsPlausibleRavenApiKey(RavenApiKey))
            return new(SettingsField.RavenApiKey, string.IsNullOrWhiteSpace(RavenApiKey)
                ? "Enter your Raven Colonial API key to share your fleet carrier's cargo, or untick the option."
                : "That does not look like a Raven Colonial API key (it has spaces or unusual characters). Paste it again.");

        if (TwitchOAuthOptions.ValidateEbsBaseUrl(TwitchEbsBaseUrl) is { } ebsError)
            return new(SettingsField.TwitchEbsBaseUrl, ebsError);

        return null;
    }
}
