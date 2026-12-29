using System.Reflection;
using System.Text.Json;
using EDNexus.App.Services;
using EDNexus.App.Telemetry;
using EDNexus.Core.Settings;
using EDNexus.Core.Twitch;
using EDNexus.Core.Voice;
using Nexus.Core.Settings;
using Nexus.Core.Voice;

namespace EDNexus.App.Tests;

/// <summary>
/// Pressing Save in Settings (#477): the draft is validated before anything changes, reaches the disk in
/// one write, and a write that fails is reported while opt-outs hold and new sharing stays off. A real <see cref="Bootstrap"/> over
/// a real settings file, with the dashboard's live services faked.
/// </summary>
public sealed class SettingsSaverTests : IDisposable
{
    private const string Token = "synthetic-token";
    private const string OldEbs = "https://old.ebs.invalid";
    private const string NewEbs = "https://new.ebs.invalid";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednexus-saver-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private readonly Bootstrap _boot;
    private readonly FakeEffects _effects;
    private readonly SettingsSaver _saver;

    public SettingsSaverTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "settings.json");
        // Each test is its own UI thread. The real dispatcher belongs to whichever test touched it first, and
        // nothing runs what is posted to it.
        _boot = new Bootstrap(new SettingsStore(_path), new AppSettings(), new CrashReporting(),
            Nexus.UI.Services.Voice.VoiceFactory.Create(EDNexus.Core.EDNexusApp.Identity), onSettingsThread: static save => save());
        _effects = new FakeEffects(_boot, () => File.Exists(_path) ? File.ReadAllText(_path) : null);
        _saver = new SettingsSaver(_boot, _effects);
    }

    public void Dispose()
    {
        _boot.TwitchCleanup.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    /// <summary>Records what was asked for, and what was on disk at the time.</summary>
    private sealed class FakeEffects(Bootstrap boot, Func<string?> disk) : ISettingsEffects
    {
        public List<string> Calls { get; } = [];
        public string? DiskAtTakeOffAir { get; private set; }
        public string? DiskAtPublish { get; private set; }
        public Exception? DeveloperModeFails { get; set; }
        public Action? InsteadOfRadio { get; set; }

        // As the player does: it copies its state into the shared settings and saves them itself.
        public void SetRadioEnabled(bool enabled)
        {
            Calls.Add($"radio {enabled}");
            if (InsteadOfRadio is { } instead) { instead(); return; }
            boot.Settings.Radio.RadioEnabled = enabled;
            Assert.True(boot.Store.TrySave(boot.Settings));
        }

        public void ClearCarrierShareError() => Calls.Add("clear carrier error");

        public Task TakeTwitchCardOffAirAsync(PendingEbsCleanup cleanup)
        {
            Calls.Add($"off air {cleanup.Endpoint} {cleanup.Token}");
            DiskAtTakeOffAir = disk();
            return Task.CompletedTask;
        }

        public void RequestTwitchPublish()
        {
            Calls.Add("publish");
            DiskAtPublish = disk();
        }

        public void SetDeveloperMode(bool enabled)
        {
            Calls.Add($"dev {enabled}");
            if (DeveloperModeFails is { } ex) throw ex;
        }
    }

    /// <summary>What the window would read back from <paramref name="s"/>, so a saved file can be compared with the draft.</summary>
    private static SettingsDraft Read(AppSettings s) => new()
    {
        CrashReporting = s.CrashReportingEnabled,
        UsageStats = s.UsageStatsEnabled,
        Eddn = s.Reporting.Eddn.Enabled,
        Inara = s.Reporting.Inara.Enabled,
        InaraApiKey = s.Reporting.Inara.ApiKey ?? "",
        SystemBodyLookup = s.Exploration.LookupSystemBodies,
        EliteBgs = s.EliteBgs.Enabled,
        SharedProjectLookup = s.Colonisation.SharedProjectLookup,
        ShareDeliveries = s.Colonisation.ShareDeliveries,
        ShareCarrierCargo = s.Colonisation.ShareCarrierCargo,
        RavenApiKey = s.Colonisation.RavenApiKey ?? "",
        TwitchCard = s.Twitch.StreamCardEnabled,
        TwitchSections = s.Twitch.Card,
        TwitchEbsBaseUrl = s.Twitch.EbsBaseUrl,
        Discord = s.Discord.Enabled,
        DiscordShowSystem = s.Discord.ShowSystem,
        DiscordShowCommander = s.Discord.ShowCommander,
        DiscordShowEarnings = s.Discord.ShowSessionEarnings,
        AutoDownloadUpdates = s.AutoDownloadUpdates,
        CloseWhenGameExits = s.CloseWhenGameExits,
        KeybindBackup = s.KeybindBackup.Enabled,
        KeybindBackupFolder = s.KeybindBackup.Folder,
        MiningThreshold = s.Mining.MinValueThreshold.ToString(System.Globalization.CultureInfo.InvariantCulture),
        AnnounceMiningSpots = s.Mining.AnnounceKnownSpots,
        GroundTargetRadius = (int)s.GroundTargets.ArrivalRadiusMetres,
        Overlay = s.Overlay.Enabled,
        OverlayOnlyWhenGameFocused = s.Overlay.OnlyWhenGameFocused,
        OverlayAlwaysVisible = s.Overlay.AlwaysVisible,
        OverlayShowSeconds = s.Overlay.ShowSeconds,
        OverlayBackgroundOpacity = s.Overlay.BackgroundOpacity,
        OverlayCreditsPerHour = s.Overlay.ShowCreditsPerHour,
        OverlayWidgets = [.. s.Overlay.Widgets.Select(w => new OverlayWidgetChoice(w.Key, w.Value.Enabled, w.Value.Scale))],
        Voice = s.Voice.Enabled,
        VoiceChoice = Speaker(s.Voice),
        DisabledCallouts = [.. s.Voice.DisabledCallouts.Order(StringComparer.Ordinal)],
        Radio = s.Radio.RadioEnabled,
        DeveloperMode = false,   // never written
    };

    private static VoiceSettings Speaker(VoiceSettings from)
    {
        var copy = new VoiceSettings();
        copy.CopyVoiceFrom(from);
        return copy;
    }

    private SettingsDraft Current() => Read(_boot.Settings) with { Radio = null };

    private AppSettings OnDisk() => new SettingsStore(_path).Peek();

    /// <summary>Everything that sends something somewhere is on, and saved.</summary>
    private void ShareEverything()
    {
        var s = _boot.Settings;
        s.CrashReportingEnabled = true;
        s.UsageStatsEnabled = true;
        s.Reporting.Eddn.Enabled = true;
        s.Reporting.Inara.Enabled = true;
        s.Colonisation.SharedProjectLookup = true;
        s.Colonisation.ShareDeliveries = true;
        s.Colonisation.ShareCarrierCargo = true;
        s.Colonisation.RavenApiKey = "synthetic-raven-key";
        s.EliteBgs.Enabled = true;
        s.Exploration.LookupSystemBodies = true;
        s.Discord.Enabled = true;
        s.Twitch.StreamCardEnabled = true;
        s.Twitch.Token = Token;
        s.Twitch.EbsBaseUrl = OldEbs;
        Assert.True(_boot.Store.TrySave(s));
    }

    private SettingsDraft ShareNothing() => Current() with
    {
        CrashReporting = false, UsageStats = false, Eddn = false, Inara = false, SharedProjectLookup = false,
        ShareCarrierCargo = false, EliteBgs = false, SystemBodyLookup = false, Discord = false, TwitchCard = false,
    };

    private void AssertNothingIsShared(AppSettings s)
    {
        Assert.False(s.CrashReportingEnabled);
        Assert.False(s.UsageStatsEnabled);
        Assert.False(s.Reporting.Eddn.Enabled);
        Assert.False(s.Reporting.Inara.Enabled);
        Assert.False(s.Colonisation.SharedProjectLookup);
        Assert.False(s.Colonisation.ShareDeliveries);   // though still ticked behind the disabled box
        Assert.False(s.Colonisation.ShareCarrierCargo);
        Assert.False(s.EliteBgs.Enabled);
        Assert.False(s.Exploration.LookupSystemBodies);
        Assert.False(s.Discord.Enabled);
        Assert.False(s.Twitch.StreamCardEnabled);
    }

    /// <summary>Every later write fails, on any OS, and the current file stays readable: a folder sits where the temp file goes.</summary>
    private string BreakStorage()
    {
        Directory.CreateDirectory(_path + ".tmp");
        return File.ReadAllText(_path);
    }

    // ---- one write --------------------------------------------------------------------------

    [Fact]
    public async Task A_save_is_one_write_whatever_it_changes()
    {
        ShareEverything();
        _boot.Settings.Twitch.StreamCardEnabled = false;
        Assert.True(_boot.Store.TrySave(_boot.Settings));
        var previous = File.ReadAllText(_path);

        var outcome = await _saver.SaveAsync(ShareNothing() with { MiningThreshold = "1234", TwitchEbsBaseUrl = NewEbs });

        Assert.Equal(new SettingsSaveOutcome(true), outcome);
        // Each write keeps the file it replaced, so a second one would have left a half-applied document here.
        Assert.Equal(previous, File.ReadAllText(_path + ".bak"));
        var saved = OnDisk();
        AssertNothingIsShared(saved);
        Assert.Equal(1234, saved.Mining.MinValueThreshold);
        Assert.Equal(NewEbs, saved.Twitch.EbsBaseUrl);
        Assert.Null(saved.Twitch.Token);
    }

    [Fact]
    public async Task Taking_a_live_card_down_writes_its_clear_in_a_complete_document()
    {
        ShareEverything();

        var outcome = await _saver.SaveAsync(ShareNothing() with { MiningThreshold = "1234", TwitchEbsBaseUrl = NewEbs });

        Assert.Equal(new SettingsSaveOutcome(true), outcome);
        // The write before the last is the queue's own, and holds everything the last one does: the clear,
        // the dropped session and every other choice.
        Assert.Equal(File.ReadAllText(_path), File.ReadAllText(_path + ".bak"));
        var before = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path + ".bak"))!;
        Assert.Equal(Token, Assert.Single(before.Twitch.PendingCleanups).Token);
        Assert.Null(before.Twitch.Token);
        AssertNothingIsShared(before);
        Assert.Equal(1234, before.Mining.MinValueThreshold);
        Assert.Null(OnDisk().Twitch.Token);
        Assert.Single(OnDisk().Twitch.PendingCleanups);
    }

    [Fact]
    public async Task Switching_the_radio_writes_a_complete_document_too()
    {
        await _saver.SaveAsync(Current() with { Radio = !_boot.Settings.Radio.RadioEnabled, MiningThreshold = "1234" });

        // The player's own write is the one before the last, and holds everything the last one does.
        Assert.Equal(File.ReadAllText(_path), File.ReadAllText(_path + ".bak"));
        Assert.Equal(1234, OnDisk().Mining.MinValueThreshold);
    }

    [Fact]
    public void Applying_together_cannot_be_nested()
    {
        Assert.Throws<InvalidOperationException>(() => _boot.ApplyTogether(() => _boot.ApplyTogether(() => { }, []), []));

        // And it is over after a throw: a single choice saves by itself again.
        _boot.ApplyCloseWhenGameExits(true);
        Assert.True(OnDisk().CloseWhenGameExits);
    }

    [Fact]
    public void An_opt_out_made_before_a_throw_still_reaches_the_file()
    {
        ShareEverything();

        var ex = Assert.Throws<InvalidOperationException>(() => _boot.ApplyTogether(() =>
        {
            _boot.ApplyEliteBgsLookup(false);
            throw new InvalidOperationException("synthetic fault");
        }, []));

        Assert.Equal("synthetic fault", ex.Message);
        Assert.False(OnDisk().EliteBgs.Enabled);
    }

    [Fact]
    public async Task Turning_callouts_off_stops_them_before_the_write()
    {
        var voice = new RecordingVoice(() => OnDisk().Voice.Enabled);
        var settings = new AppSettings();
        settings.Voice.Enabled = true;
        Assert.True(_boot.Store.TrySave(settings));
        var boot = new Bootstrap(new SettingsStore(_path), settings, new CrashReporting(),
            new VoiceService(voice, new Dictionary<VoiceEngine, ISpeechEngine>(), voice, run => run()));
        try
        {
            var saver = new SettingsSaver(boot, new FakeEffects(boot, () => null));
            await saver.SaveAsync(Read(settings) with { Radio = null, Voice = false });
        }
        finally { boot.TwitchCleanup.Dispose(); }

        Assert.True(Assert.Single(voice.EnabledOnDiskAtStop));
        Assert.False(OnDisk().Voice.Enabled);
    }

    /// <summary>A system voice that notes, at each stop, whether the file still says callouts are on.</summary>
    private sealed class RecordingVoice(Func<bool> enabledOnDisk) : IVoice, IClipPlayer
    {
        public List<bool> EnabledOnDiskAtStop { get; } = [];
        public bool IsAvailable => true;
        public IReadOnlyList<string> AvailableVoices => [];
        public string? SelectedVoice => null;
        public void SetVoice(string? name) { }
        public void SetVolume(int percent) { }
        public void Speak(string text) { }
        public void Stop() => EnabledOnDiskAtStop.Add(enabledOnDisk());
        public Task PlayAsync(SpeechClip clip, CancellationToken ct) => Task.CompletedTask;
    }

    // ---- round trip -------------------------------------------------------------------------

    [Fact]
    public async Task Every_field_of_the_draft_reaches_the_file()
    {
        // Set directly: applying these as "on" would start the overlay, the voice or a backup on a test machine.
        var s = _boot.Settings;
        s.CrashReportingEnabled = s.UsageStatsEnabled = true;
        s.Overlay.Enabled = s.Voice.Enabled = s.KeybindBackup.Enabled = true;
        s.Voice.Engine = VoiceEngine.Phonon;
        s.Colonisation.SharedProjectLookup = false;
        var was = Read(s);

        var draft = new SettingsDraft
        {
            CrashReporting = false,
            UsageStats = false,
            Eddn = !was.Eddn,
            Inara = !was.Inara,
            InaraApiKey = "synthetic-inara-key",
            SystemBodyLookup = !was.SystemBodyLookup,
            EliteBgs = !was.EliteBgs,
            SharedProjectLookup = true,
            ShareDeliveries = true,
            ShareCarrierCargo = true,
            RavenApiKey = "synthetic-raven-key",
            TwitchCard = true,
            TwitchSections = new TwitchCardSections
            {
                Commander = false, Credits = true, Ship = false, Location = false, Carrier = false,
                Exobiology = false, Mining = false, Missions = false, Cargo = false, SessionEarnings = true,
            },
            TwitchEbsBaseUrl = NewEbs,
            Discord = !was.Discord,
            DiscordShowSystem = !was.DiscordShowSystem,
            DiscordShowCommander = !was.DiscordShowCommander,
            DiscordShowEarnings = !was.DiscordShowEarnings,
            AutoDownloadUpdates = !was.AutoDownloadUpdates,
            CloseWhenGameExits = !was.CloseWhenGameExits,
            KeybindBackup = false,
            KeybindBackupFolder = Path.Combine(_dir, "keybinds"),
            MiningThreshold = "54321",
            AnnounceMiningSpots = !was.AnnounceMiningSpots,
            GroundTargetRadius = was.GroundTargetRadius + 7,
            Overlay = false,
            OverlayOnlyWhenGameFocused = !was.OverlayOnlyWhenGameFocused,
            OverlayAlwaysVisible = !was.OverlayAlwaysVisible,
            OverlayShowSeconds = was.OverlayShowSeconds + 3,
            OverlayBackgroundOpacity = 0.25,
            OverlayCreditsPerHour = !was.OverlayCreditsPerHour,
            OverlayWidgets = [new OverlayWidgetChoice("compass", false, 1.5), new OverlayWidgetChoice("radar", true, 0.75)],
            Voice = false,
            VoiceChoice = new VoiceSettings { VoiceName = "Synthetic voice", PhononVoice = "synthetic", Volume = 42 },
            DisabledCallouts = [nameof(VoiceCalloutKind.AmmoLow), nameof(VoiceCalloutKind.FuelLow)],
            Radio = !was.Radio,
            DeveloperMode = false,
        };
        // A field added to the draft must be given a value here that a forgotten Apply would fail to save.
        foreach (var p in typeof(SettingsDraft).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.Name != nameof(SettingsDraft.DeveloperMode))
                Assert.True(JsonSerializer.Serialize(p.GetValue(was)) != JsonSerializer.Serialize(p.GetValue(draft)), $"{p.Name} is not changed by this test");

        var outcome = await _saver.SaveAsync(draft);

        Assert.Equal(new SettingsSaveOutcome(true), outcome);
        Assert.Equal(JsonSerializer.Serialize(draft), JsonSerializer.Serialize(Read(OnDisk())));
    }

    [Fact]
    public async Task What_the_commander_left_alone_stays_as_it_was()
    {
        _boot.Settings.GroundTargets.ArrivalRadiusMetres = 321;

        await _saver.SaveAsync(Current() with { CrashReporting = null, UsageStats = null, GroundTargetRadius = null, Radio = null });

        var saved = OnDisk();
        Assert.Null(saved.CrashReportingEnabled);   // an unanswered prompt is not a refusal
        Assert.Null(saved.UsageStatsEnabled);
        Assert.Equal(321, saved.GroundTargets.ArrivalRadiusMetres);
        Assert.DoesNotContain(_effects.Calls, c => c.StartsWith("radio", StringComparison.Ordinal));
    }

    // ---- invalid drafts ---------------------------------------------------------------------

    public static TheoryData<SettingsField, string> InvalidDrafts => new()
    {
        { SettingsField.MiningThreshold, "whole number of credits" },
        { SettingsField.RavenApiKey, "Enter your Raven Colonial API key" },
        { SettingsField.TwitchEbsBaseUrl, "" },
    };

    [Theory]
    [MemberData(nameof(InvalidDrafts))]
    public async Task An_invalid_draft_applies_nothing_and_names_the_field(SettingsField field, string message)
    {
        ShareEverything();
        var file = File.ReadAllText(_path);
        var memory = JsonSerializer.Serialize(_boot.Settings);
        var draft = ShareNothing();
        draft = field switch
        {
            SettingsField.MiningThreshold => draft with { MiningThreshold = "lots" },
            SettingsField.RavenApiKey => draft with { ShareCarrierCargo = true, RavenApiKey = " " },
            _ => draft with { TwitchEbsBaseUrl = "http://ebs.example.com" },
        };

        var outcome = await _saver.SaveAsync(draft);

        Assert.False(outcome.Saved);
        Assert.Equal(field, outcome.Invalid);
        Assert.False(string.IsNullOrWhiteSpace(outcome.Error));
        Assert.Contains(message, outcome.Error);
        Assert.Equal(memory, JsonSerializer.Serialize(_boot.Settings));
        Assert.Equal(file, File.ReadAllText(_path));
        Assert.Empty(_effects.Calls);
    }

    // ---- failed writes ----------------------------------------------------------------------

    [Fact]
    public async Task When_the_write_fails_it_says_so_opt_outs_hold_and_the_previous_file_is_intact()
    {
        ShareEverything();
        var previous = BreakStorage();

        var outcome = await _saver.SaveAsync(ShareNothing() with { DeveloperMode = true });

        Assert.False(outcome.Saved);
        Assert.Null(outcome.Invalid);
        Assert.Contains("could not be saved", outcome.Error);
        Assert.Contains("lost when EDNexus closes", outcome.Error);
        AssertNothingIsShared(_boot.Settings);
        Assert.Equal(previous, File.ReadAllText(_path));
        // The card still comes down for viewers; nothing that belongs to a finished Save runs.
        Assert.Equal([$"off air {OldEbs}/api/update-state {Token}", "publish"], _effects.Calls);
    }

    [Fact]
    public async Task When_the_write_fails_nothing_new_is_shared_and_the_rest_holds()
    {
        ShareEverything();
        var everything = Current() with
        {
            DiscordShowSystem = true, DiscordShowCommander = true, DiscordShowEarnings = true,
            TwitchSections = Sections(true), MiningThreshold = "777",
        };
        var s = _boot.Settings;
        s.CrashReportingEnabled = s.UsageStatsEnabled = null;
        s.Reporting.Eddn.Enabled = s.Reporting.Inara.Enabled = false;
        s.Colonisation.SharedProjectLookup = s.Colonisation.ShareDeliveries = s.Colonisation.ShareCarrierCargo = false;
        s.EliteBgs.Enabled = s.Exploration.LookupSystemBodies = false;
        s.Discord.Enabled = s.Discord.ShowSystem = s.Discord.ShowCommander = s.Discord.ShowSessionEarnings = false;
        s.Twitch.StreamCardEnabled = false;
        s.Twitch.Card = Sections(false);
        Assert.True(_boot.Store.TrySave(s));
        var was = Current();
        bool? discordTold = null;
        _boot.DiscordSettingsChanged += d => discordTold = d.Enabled;
        BreakStorage();

        var outcome = await _saver.SaveAsync(everything);

        Assert.False(outcome.Saved);
        Assert.Contains("nothing new is being shared", outcome.Error);
        // Sharing is exactly as it was, unanswered questions included; the ordinary change holds.
        Assert.Equal(JsonSerializer.Serialize(was with { MiningThreshold = "777" }), JsonSerializer.Serialize(Current()));
        Assert.False(discordTold);
        Assert.Empty(_effects.Calls);   // no publish, and no "sharing is back on" either

        // The same draft goes through once the disk works.
        Directory.Delete(_path + ".tmp");
        Assert.Equal(new SettingsSaveOutcome(true), await _saver.SaveAsync(everything));
        Assert.Equal(JsonSerializer.Serialize(everything with { Radio = false }), JsonSerializer.Serialize(Read(OnDisk()) with { Radio = false }));
        Assert.True(discordTold);
    }

    [Fact]
    public async Task Changing_the_Twitch_server_never_puts_the_old_token_next_to_the_new_address()
    {
        ShareEverything();
        // The radio comes after the Twitch step, so the queued clear is written and the final write fails.
        _effects.InsteadOfRadio = () => BreakStorage();

        var outcome = await _saver.SaveAsync(Current() with { TwitchEbsBaseUrl = NewEbs, Radio = true });

        Assert.False(outcome.Saved);
        var twitch = OnDisk().Twitch;
        Assert.Equal(NewEbs, twitch.EbsBaseUrl);
        Assert.Null(twitch.Token);   // or the next start would send it to a server it was not made for
        var clear = Assert.Single(twitch.PendingCleanups);
        Assert.Equal((OldEbs + "/api/update-state", Token), (clear.Endpoint, clear.Token));
    }

    private static TwitchCardSections Sections(bool on)
    {
        var card = new TwitchCardSections();
        foreach (var p in typeof(TwitchCardSections).GetProperties()) p.SetValue(card, on);
        return card;
    }

    [Fact]
    public async Task When_the_settings_path_cannot_be_a_file_the_save_fails()
    {
        Directory.CreateDirectory(_path);

        var outcome = await _saver.SaveAsync(Current() with { Eddn = false });

        Assert.False(outcome.Saved);
        Assert.NotNull(outcome.Error);
        Assert.False(_boot.Settings.Reporting.Eddn.Enabled);
        Assert.Empty(_effects.Calls);   // and a card that was not on the air is not put there
    }

    [Fact]
    public async Task Saving_again_once_the_disk_works_keeps_everything()
    {
        ShareEverything();
        BreakStorage();
        var draft = ShareNothing();
        Assert.False((await _saver.SaveAsync(draft)).Saved);
        Directory.Delete(_path + ".tmp");

        var outcome = await _saver.SaveAsync(draft);

        Assert.Equal(new SettingsSaveOutcome(true), outcome);
        AssertNothingIsShared(OnDisk());
        Assert.Equal(Token, Assert.Single(OnDisk().Twitch.PendingCleanups).Token);
    }

    [Fact]
    public async Task A_clear_queued_by_a_save_that_failed_is_written_on_the_next_retry_round()
    {
        ShareEverything();
        BreakStorage();
        await _saver.SaveAsync(Current() with { TwitchCard = false });
        Directory.Delete(_path + ".tmp");
        Assert.Empty(OnDisk().Twitch.PendingCleanups);

        // The round saves what it owes before it sends anything.
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _boot.TwitchCleanup.RetryPendingAsync(cancelled.Token));

        Assert.Equal(Token, Assert.Single(OnDisk().Twitch.PendingCleanups).Token);
    }

    // ---- effects ----------------------------------------------------------------------------

    [Fact]
    public async Task Outside_effects_run_after_the_write_with_the_clear_already_on_disk()
    {
        ShareEverything();

        await _saver.SaveAsync(Current() with { TwitchCard = false, DeveloperMode = true });

        Assert.Equal(["clear carrier error", $"off air {OldEbs}/api/update-state {Token}", "publish", "dev True"], _effects.Calls);
        // A crash from here on cannot lose the clear.
        var atClear = JsonSerializer.Deserialize<AppSettings>(_effects.DiskAtTakeOffAir!)!;
        Assert.False(atClear.Twitch.StreamCardEnabled);
        Assert.Equal(Token, Assert.Single(atClear.Twitch.PendingCleanups).Token);
        Assert.NotNull(_effects.DiskAtPublish);
    }

    [Fact]
    public async Task An_effect_of_a_choice_that_throws_does_not_stop_the_others_or_the_write()
    {
        ShareEverything();
        _boot.DiscordSettingsChanged += _ => throw new InvalidOperationException("synthetic fault");

        var outcome = await _saver.SaveAsync(ShareNothing() with { MiningThreshold = "777" });

        Assert.True(outcome.Saved);
        Assert.Contains("not all of them could be put into effect", outcome.Error);
        Assert.Contains("synthetic fault", outcome.Error);
        AssertNothingIsShared(OnDisk());
        Assert.Equal(777, OnDisk().Mining.MinValueThreshold);
    }

    [Fact]
    public async Task An_effect_that_fails_after_the_write_is_not_reported_as_a_failed_save()
    {
        _effects.DeveloperModeFails = new InvalidOperationException("synthetic fault");

        var outcome = await _saver.SaveAsync(Current() with { DeveloperMode = true });

        Assert.True(outcome.Saved);
        Assert.StartsWith("Your settings were saved", outcome.Error);
        Assert.Contains("synthetic fault", outcome.Error);
    }

    // ---- backing keybinds up by hand ----------------------------------------------------------

    [Fact]
    public async Task Backing_up_to_a_folder_as_typed_leaves_the_settings_to_Save()
    {
        var typed = Path.Combine(_dir, "typed");
        _boot.Settings.KeybindBackup.Folder = Path.Combine(_dir, "saved");

        var running = _boot.BackUpKeybindsToAsync($" {typed} ");
        Assert.Equal(Path.Combine(_dir, "saved"), _boot.Settings.KeybindBackup.Folder);   // not even while it runs
        await _saver.SaveAsync(Current() with { KeybindBackupFolder = typed });
        var monitor = await running;

        Assert.Equal(typed, monitor.LastFolder);
        Assert.Equal(typed, _boot.Settings.KeybindBackup.Folder);
        Assert.Equal(typed, OnDisk().KeybindBackup.Folder);
        // Now that it is the saved folder, the app's own monitor does it, one run at a time.
        Assert.Same(_boot.KeybindBackup, await _boot.BackUpKeybindsToAsync(typed));
    }

    [Fact]
    public async Task Backups_by_hand_to_the_same_unsaved_folder_run_one_after_another()
    {
        var typed = Path.Combine(_dir, "typed");
        var order = new List<int>();
        var first = new TaskCompletionSource();

        var a = _boot.RunElsewhereAsync(async () => { await first.Task; order.Add(1); });
        var b = _boot.RunElsewhereAsync(() => { order.Add(2); return Task.CompletedTask; });
        Assert.False(b.IsCompleted);
        first.SetException(new IOException("synthetic fault"));

        await Assert.ThrowsAsync<IOException>(() => a);
        await b;   // a failed run does not stop the next one
        Assert.Equal([2], order);
        Assert.Equal(typed, (await _boot.BackUpKeybindsToAsync(typed)).LastFolder);
    }
}
