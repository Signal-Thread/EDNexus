using System.Diagnostics;
using EDNexus.App.Telemetry;
using EDNexus.App.ViewModels;
using EDNexus.Core.Twitch;
using Nexus.Core.Settings;
using Nexus.Core.Telemetry;

namespace EDNexus.App.Services;

/// <summary>How a Save ended.</summary>
/// <param name="Saved">Whether the settings are on disk.</param>
/// <param name="Error">What to tell the commander, or null when there is nothing to say.</param>
/// <param name="Invalid">The field that was refused; nothing was applied then.</param>
public sealed record SettingsSaveOutcome(bool Saved, string? Error = null, SettingsField? Invalid = null);

/// <summary>What a Save does beyond the settings themselves: the live services the dashboard owns.</summary>
public interface ISettingsEffects
{
    /// <summary>Switches the radio player, which copies its own state into the settings and saves them itself.</summary>
    void SetRadioEnabled(bool enabled);

    /// <summary>Drops the "carrier sharing stopped itself" error.</summary>
    void ClearCarrierShareError();

    /// <summary>Sends a clear that is already queued for retry, ordered after any publish in flight.</summary>
    Task TakeTwitchCardOffAirAsync(PendingEbsCleanup cleanup);

    /// <summary>Asks the stream card to publish without waiting for a journal event.</summary>
    void RequestTwitchPublish();

    /// <summary>Switches developer mode; leaving it rebuilds the engine host.</summary>
    void SetDeveloperMode(bool enabled);
}

/// <summary>
/// Saves a <see cref="SettingsDraft"/>: validates it, applies it through <see cref="Bootstrap"/>'s
/// <c>Apply*</c> methods inside one <see cref="Bootstrap.ApplyTogether"/>, so a Save is one disk
/// write, then runs what reaches outside the app. Call on the UI thread, where the settings are edited.
/// </summary>
/// <remarks>
/// <para>Two choices cost one more write each, by their owners: taking a live stream card off the air (the
/// clear must be on disk before it is sent) and switching the radio (its player saves its own state).</para>
/// <para>Choices that can stop data leaving this machine are applied first, and every step runs even if
/// another throws, so an opt-out never waits on, or is lost to, anything else. After a failed write the
/// choices hold for this run, except sharing that was newly switched on: that goes back off.</para>
/// </remarks>
public sealed class SettingsSaver(Bootstrap boot, ISettingsEffects effects)
{
    private const string UntilSaved = " What you switched off is off and nothing new is being shared, but your changes will be lost when EDNexus closes unless a later save works. Press Save to try again.";

    /// <summary>Validates, applies and saves <paramref name="draft"/>.</summary>
    public async Task<SettingsSaveOutcome> SaveAsync(SettingsDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.Validate(out var miningThreshold) is { } invalid)
            return new SettingsSaveOutcome(false, invalid.Message, invalid.Field);

        var cardWasOn = boot.Settings.Twitch.StreamCardEnabled;
        var before = FeatureStates.Capture(boot.Settings);
        PendingEbsCleanup? takeOffAir = null;
        List<Exception> faults = [];
        var result = boot.ApplyTogether(() => takeOffAir = Apply(draft, miningThreshold, cardWasOn, faults), faults);

        // Switching it back on is the commander acting on the error, so the red bar has done its job.
        if (boot.Settings.Colonisation.ShareCarrierCargo) effects.ClearCarrierShareError();

        // Stopping publishes is not enough: the EBS would keep serving the last card to every viewer who
        // opens the stream. An opt-out, so it is sent whether or not the settings reached the disk.
        // Awaited because leaving developer mode below rebuilds the host, disposing the card service and
        // its HTTP client mid-request.
        if (takeOffAir is not null)
        {
            // Best-effort: the clear is already queued for retry.
            try { await effects.TakeTwitchCardOffAirAsync(takeOffAir); }
            catch (Exception ex) { Failures.Report("Twitch card: take off air", ex); }
        }

        if (!result.Saved)
        {
            // A section just hidden must still leave the viewers' screens; a card that was not on the air
            // is not put there by a Save that failed.
            if (cardWasOn) effects.RequestTwitchPublish();
            return new SettingsSaveOutcome(false, result.Error + UntilSaved);
        }

        Trace.TraceInformation("Settings: saved by user");
        try
        {
            // Switching the card on (or changing which sections show) changes what viewers should see
            // without touching the commander picture, so the publisher has nothing to react to, and with
            // the game closed no journal event is coming to nudge it.
            effects.RequestTwitchPublish();
            effects.SetDeveloperMode(draft.DeveloperMode);
            // The consent answers themselves are not reported as changes.
            var after = FeatureStates.Capture(boot.Settings);
            boot.Usage.ReportChanges(new Dictionary<string, bool>(before) { ["crash_reports"] = after["crash_reports"] }, after);
        }
        catch (Exception ex)
        {
            Failures.Report("Settings: after save", ex);
            faults.Add(ex);
        }
        return new SettingsSaveOutcome(true, faults.Count == 0
            ? null
            : $"Your settings were saved, but not all of them could be put into effect: {faults[0].Message}");
    }

    /// <summary>Applies every choice; what a step throws goes into <paramref name="faults"/> and stops no other step.</summary>
    /// <returns>The queued clear for a card that has to come off the air, or null.</returns>
    private PendingEbsCleanup? Apply(SettingsDraft d, int miningThreshold, bool cardWasOn, List<Exception> faults)
    {
        void Step(Action step)
        {
            try { step(); }
            catch (Exception ex)
            {
                Failures.Report("Settings: apply", ex);
                faults.Add(ex);
            }
        }

        // What can leave this machine, first. The publisher reads the card switch live; the rest of the
        // Twitch step waits until the end.
        if (!d.TwitchCard) boot.Settings.Twitch.StreamCardEnabled = false;
        Step(() => boot.ApplyReportingChoice(d.Eddn, d.Inara, d.InaraApiKey));
        // An opt-in to send deliveries is never kept alive behind a disabled checkbox.
        Step(() => boot.ApplyShareDeliveries(d.SharedProjectLookup && d.ShareDeliveries));
        Step(() => boot.ApplyShareCarrierCargo(d.ShareCarrierCargo, d.RavenApiKey));
        Step(() => boot.ApplySharedProjectLookup(d.SharedProjectLookup));
        Step(() => boot.ApplyEliteBgsLookup(d.EliteBgs));
        Step(() => boot.ApplySystemBodyLookup(d.SystemBodyLookup));
        if (d.UsageStats is { } usage) Step(() => boot.ApplyUsageStatsChoice(usage));
        if (d.CrashReporting is { } crash) Step(() => boot.ApplyCrashReportingChoice(crash));
        Step(() => boot.ApplyDiscordChoice(d.Discord, d.DiscordShowSystem, d.DiscordShowCommander, d.DiscordShowEarnings));
        Step(() => boot.ApplyVoiceChoice(d.Voice, d.VoiceChoice, d.DisabledCallouts));

        Step(() => boot.ApplyAutoDownloadChoice(d.AutoDownloadUpdates));
        Step(() => boot.ApplyCloseWhenGameExits(d.CloseWhenGameExits));
        Step(() => boot.ApplyKeybindBackup(d.KeybindBackup, d.KeybindBackupFolder));
        Step(() => boot.ApplyMiningThreshold(miningThreshold));
        Step(() => boot.ApplyMiningSpotAnnouncements(d.AnnounceMiningSpots));
        if (d.GroundTargetRadius is { } radius) Step(() => boot.ApplyGroundTargetRadius(radius));
        Step(() => boot.ApplyOverlayDisplay(d.OverlayOnlyWhenGameFocused, d.OverlayAlwaysVisible, d.OverlayShowSeconds, d.OverlayBackgroundOpacity));
        Step(() => boot.ApplyOverlayCreditsPerHour(d.OverlayCreditsPerHour));
        Step(() => boot.ApplyOverlayChoice(d.Overlay));
        foreach (var w in d.OverlayWidgets) Step(() => boot.ApplyOverlayWidget(w.Id, w.Enabled, w.Scale));

        // Last, because these can write the settings file themselves and must not write half a Save.
        PendingEbsCleanup? takeOffAir = null;
        Step(() => takeOffAir = boot.ApplyTwitchChoice(d.TwitchCard, d.TwitchSections, d.TwitchEbsBaseUrl, cardWasOn));
        if (d.Radio is { } radio) Step(() => effects.SetRadioEnabled(radio));
        return takeOffAir;
    }
}

/// <summary>The real effects: the live dashboard, or only what <see cref="Bootstrap"/> can do without one.</summary>
internal sealed class DashboardSettingsEffects(Bootstrap boot, MainWindowViewModel? dashboard) : ISettingsEffects
{
    public void SetRadioEnabled(bool enabled) => dashboard?.ApplyRadioEnabled(enabled);

    public void ClearCarrierShareError() => dashboard?.ClearCarrierShareError();

    public async Task TakeTwitchCardOffAirAsync(PendingEbsCleanup cleanup)
    {
        if (dashboard?.TwitchCard is { } card)
            boot.TwitchCleanup.Complete(cleanup, await card.TakeOffAirAsync(cleanup.Endpoint, cleanup.Token));
    }

    public void RequestTwitchPublish() => dashboard?.TwitchCard?.RequestPublish();

    public void SetDeveloperMode(bool enabled)
    {
        // The dashboard owns the switch so leaving developer mode can tear down the fabricated engine
        // before reporting is un-suppressed.
        if (dashboard is not null) dashboard.SetDeveloperMode(enabled);
        else boot.Dev.Enabled = enabled;
    }
}
