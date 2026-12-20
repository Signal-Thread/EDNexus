using Nexus.Core.Radio;
using Nexus.Core.Settings;
using Xunit;

namespace Nexus.Core.Tests.Radio;

public class RadioStationCatalogTests
{
    [Fact]
    public void Next_from_null_starts_at_first_station()
        => Assert.Equal(RadioStationCatalog.Stations[0].Id, RadioStationCatalog.Next(null).Id);

    [Fact]
    public void Previous_from_null_starts_at_first_station()
        => Assert.Equal(RadioStationCatalog.Stations[0].Id, RadioStationCatalog.Previous(null).Id);

    [Fact]
    public void Next_advances_by_one_and_wraps_to_the_start()
    {
        var stations = RadioStationCatalog.Stations;
        for (var i = 0; i < stations.Count - 1; i++)
            Assert.Equal(stations[i + 1].Id, RadioStationCatalog.Next(stations[i].Id).Id);

        Assert.Equal(stations[0].Id, RadioStationCatalog.Next(stations[^1].Id).Id);
    }

    [Fact]
    public void Previous_goes_back_by_one_and_wraps_to_the_end()
    {
        var stations = RadioStationCatalog.Stations;
        for (var i = 1; i < stations.Count; i++)
            Assert.Equal(stations[i - 1].Id, RadioStationCatalog.Previous(stations[i].Id).Id);

        Assert.Equal(stations[^1].Id, RadioStationCatalog.Previous(stations[0].Id).Id);
    }

    [Fact]
    public void Find_returns_null_for_unknown_or_missing_id()
    {
        Assert.Null(RadioStationCatalog.Find(null));
        Assert.Null(RadioStationCatalog.Find("not-a-real-station"));
    }
}

public class RadioPlayerServiceTests
{
    [Fact]
    public void Constructing_without_settings_never_throws_and_starts_stopped()
    {
        using var radio = new RadioPlayerService();
        var snapshot = radio.Snapshot;

        Assert.False(snapshot.Enabled);
        Assert.Null(snapshot.Station);
        Assert.Equal(RadioPlaybackStatus.Stopped, snapshot.Status);
    }

    [Fact]
    public void Constructing_with_settings_seeds_the_last_saved_state()
    {
        var settings = new NexusSettings
        {
            Radio = new RadioSettings
            {
                RadioEnabled = true,
                RadioLastStation = RadioStationCatalog.Stations[1].Id,
                RadioVolume = 77,
                RadioMute = true,
            },
        };

        using var radio = new RadioPlayerService(settings);
        var snapshot = radio.Snapshot;

        Assert.True(snapshot.Enabled);
        Assert.Equal(RadioStationCatalog.Stations[1].Id, snapshot.Station?.Id);
        Assert.Equal(77, snapshot.Volume);
        Assert.True(snapshot.Muted);
    }

    [Fact]
    public async Task SetVolumeAsync_clamps_to_0_100_and_persists()
    {
        var settings = new NexusSettings();
        var store = new SettingsFileStore<NexusSettings>(Path.Combine(Path.GetTempPath(), $"ednexus-radio-test-{Guid.NewGuid():N}.json"));
        using var radio = new RadioPlayerService(settings, store);

        await radio.SetVolumeAsync(500, TestContext.Current.CancellationToken);
        Assert.Equal(100, radio.Snapshot.Volume);
        Assert.Equal(100, settings.Radio.RadioVolume);

        await radio.SetVolumeAsync(-20, TestContext.Current.CancellationToken);
        Assert.Equal(0, radio.Snapshot.Volume);
        Assert.Equal(0, settings.Radio.RadioVolume);
    }

    [Fact]
    public async Task Volume_changes_apply_at_once_but_the_disk_write_waits_and_is_flushed_on_dispose()
    {
        using var temp = new TempRadioSettings(wasPlaying: false);
        var radio = new RadioPlayerService(temp.Settings, temp.Store, saveDelay: TimeSpan.FromHours(1));

        // A slider drag: many steps in quick succession.
        for (var v = 10; v <= 70; v += 10) await radio.SetVolumeAsync(v, TestContext.Current.CancellationToken);

        Assert.Equal(70, radio.Snapshot.Volume);            // the player has it now
        Assert.Equal(70, temp.Settings.Radio.RadioVolume);  // and so do the in-memory settings
        Assert.Equal(50, temp.Reload().RadioVolume);        // but it hasn't hit the disk yet

        radio.Dispose();                                    // app shutdown

        Assert.Equal(70, temp.Reload().RadioVolume);
    }

    [Fact]
    public async Task A_debounced_volume_write_lands_once_the_changes_go_quiet()
    {
        using var temp = new TempRadioSettings(wasPlaying: false);
        using var radio = new RadioPlayerService(temp.Settings, temp.Store, saveDelay: TimeSpan.FromMilliseconds(50));

        await radio.SetVolumeAsync(33, TestContext.Current.CancellationToken);

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (temp.Reload().RadioVolume != 33 && DateTime.UtcNow < deadline) await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Equal(33, temp.Reload().RadioVolume);
    }

    [Fact]
    public async Task The_delayed_volume_save_runs_on_the_settings_owner_not_the_timer_thread()
    {
        using var temp = new TempRadioSettings(wasPlaying: false);
        var posted = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        using var radio = new RadioPlayerService(temp.Settings, temp.Store,
            saveDelay: TimeSpan.FromMilliseconds(10), postSave: posted.Enqueue);

        await radio.SetVolumeAsync(64, TestContext.Current.CancellationToken);

        // The timer fires, but only hands the save to the owner; nothing is written from its thread.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (posted.IsEmpty && DateTime.UtcNow < deadline) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(posted.TryDequeue(out var save));
        Assert.Equal(50, temp.Reload().RadioVolume);

        save!();   // the owner (the UI thread, in the app) runs it
        Assert.Equal(64, temp.Reload().RadioVolume);
    }

    [Fact]
    public async Task A_failed_delayed_save_is_retried_rather_than_dropped()
    {
        // Point the store at a path that is currently a directory, so every write fails.
        var path = Path.Combine(Path.GetTempPath(), $"ednexus-radio-test-{Guid.NewGuid():N}.json");
        Directory.CreateDirectory(path);
        try
        {
            var store = new SettingsFileStore<NexusSettings>(path);
            var settings = new NexusSettings();
            var posted = new System.Collections.Concurrent.ConcurrentQueue<Action>();
            using var radio = new RadioPlayerService(settings, store,
                saveDelay: TimeSpan.FromMilliseconds(10), postSave: posted.Enqueue);

            await radio.SetVolumeAsync(42, TestContext.Current.CancellationToken);

            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (posted.IsEmpty && DateTime.UtcNow < deadline) await Task.Delay(10, TestContext.Current.CancellationToken);
            Assert.True(posted.TryDequeue(out var firstTry));
            firstTry!();   // fails: the path is a directory
            Assert.False(File.Exists(path));

            // The write became possible again; the save must still be pending and re-armed.
            Directory.Delete(path);
            deadline = DateTime.UtcNow.AddSeconds(10);
            while (!File.Exists(path) && DateTime.UtcNow < deadline)
            {
                if (posted.TryDequeue(out var retry)) retry();
                else await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            Assert.Equal(42, new SettingsFileStore<NexusSettings>(path).Load().Radio.RadioVolume);
        }
        finally
        {
            if (Directory.Exists(path)) Directory.Delete(path);
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Concurrent_saves_to_one_store_are_serialized()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ednexus-settings-test-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsFileStore<NexusSettings>(path);
            var settings = new NexusSettings();
            var failures = 0;

            Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ =>
            {
                if (!store.TrySave(settings)) Interlocked.Increment(ref failures);
            });

            Assert.Equal(0, failures);
            Assert.NotNull(new SettingsFileStore<NexusSettings>(path).Load());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task An_immediate_save_also_covers_a_pending_volume_change()
    {
        using var temp = new TempRadioSettings(wasPlaying: false);
        using var radio = new RadioPlayerService(temp.Settings, temp.Store, saveDelay: TimeSpan.FromHours(1));

        await radio.SetVolumeAsync(25, TestContext.Current.CancellationToken);
        await radio.SetMuteAsync(true, TestContext.Current.CancellationToken);   // saved immediately, carrying the volume with it

        var saved = temp.Reload();
        Assert.Equal(25, saved.RadioVolume);
        Assert.True(saved.RadioMute);
    }

    [Fact]
    public async Task SetMuteAsync_updates_snapshot_and_persists()
    {
        var settings = new NexusSettings();
        using var radio = new RadioPlayerService(settings);

        await radio.SetMuteAsync(true, TestContext.Current.CancellationToken);
        Assert.True(radio.Snapshot.Muted);
        Assert.True(settings.Radio.RadioMute);
    }

    [Fact]
    public async Task SetEnabledAsync_false_stops_playback_and_persists()
    {
        var settings = new NexusSettings();
        using var radio = new RadioPlayerService(settings);

        await radio.SetEnabledAsync(true, TestContext.Current.CancellationToken);
        Assert.True(settings.Radio.RadioEnabled);

        await radio.SetEnabledAsync(false, TestContext.Current.CancellationToken);
        Assert.False(settings.Radio.RadioEnabled);
        Assert.Equal(RadioPlaybackStatus.Stopped, radio.Snapshot.Status);
    }

    [Fact]
    public async Task RestoreAsync_is_a_no_op_when_nothing_was_previously_enabled()
    {
        using var radio = new RadioPlayerService();
        await radio.RestoreAsync(TestContext.Current.CancellationToken);

        Assert.Equal(RadioPlaybackStatus.Stopped, radio.Snapshot.Status);
    }

    // --- #140: the radio must not start on launch unless it was playing when the app closed. ---

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(true, false, true, false)]  // was paused/stopped at shutdown (the #140 case)
    [InlineData(false, true, true, false)]  // radio feature off
    [InlineData(true, true, false, false)]  // no station tuned
    public void ShouldResumeOnLaunch_requires_enabled_playing_and_a_station(
        bool enabled, bool wasPlaying, bool hasStation, bool expected)
    {
        var radio = new RadioSettings
        {
            RadioEnabled = enabled,
            RadioWasPlaying = wasPlaying,
            RadioLastStation = hasStation ? RadioStationCatalog.Stations[0].Id : null,
        };

        Assert.Equal(expected, RadioPlayerService.ShouldResumeOnLaunch(radio));
    }

    [Fact]
    public void ShouldResumeOnLaunch_is_false_for_missing_settings_or_retired_station()
    {
        Assert.False(RadioPlayerService.ShouldResumeOnLaunch(null));
        Assert.False(RadioPlayerService.ShouldResumeOnLaunch(new RadioSettings()));
        Assert.False(RadioPlayerService.ShouldResumeOnLaunch(new RadioSettings
        {
            RadioEnabled = true,
            RadioWasPlaying = true,
            RadioLastStation = "retired-station",
        }));
    }

    [Fact]
    public async Task RestoreAsync_stays_silent_when_radio_was_enabled_but_not_playing()
    {
        // Settings as left by a session where the user played a station and then paused it —
        // or by a pre-#140 build, which never wrote RadioWasPlaying.
        var settings = new NexusSettings
        {
            Radio = new RadioSettings
            {
                RadioEnabled = true,
                RadioLastStation = RadioStationCatalog.Stations[0].Id,
            },
        };
        using var radio = new RadioPlayerService(settings);

        await radio.RestoreAsync(TestContext.Current.CancellationToken);

        // Had it tried to play, the status would have moved to Buffering/Playing (or Error if no libvlc).
        Assert.Equal(RadioPlaybackStatus.Stopped, radio.Snapshot.Status);
        Assert.Null(radio.Snapshot.LastError);
    }

    [Fact]
    public void Legacy_settings_without_RadioWasPlaying_load_as_not_playing()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ednexus-radio-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path,
                """{ "Radio": { "RadioEnabled": true, "RadioLastStation": "radio-sidewinder", "RadioVolume": 40 } }""");

            var settings = new SettingsFileStore<NexusSettings>(path).Load();

            Assert.True(settings.Radio.RadioEnabled);
            Assert.False(settings.Radio.RadioWasPlaying);
            Assert.False(RadioPlayerService.ShouldResumeOnLaunch(settings.Radio));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>A throwaway settings file, seeded as a session that was playing when it closed.</summary>
    private sealed class TempRadioSettings : IDisposable
    {
        public TempRadioSettings(bool wasPlaying = true)
        {
            Store = new SettingsFileStore<NexusSettings>(Path.Combine(Path.GetTempPath(), $"ednexus-radio-test-{Guid.NewGuid():N}.json"));
            Settings = new NexusSettings
            {
                Radio = new RadioSettings
                {
                    RadioEnabled = true,
                    RadioWasPlaying = wasPlaying,
                    RadioLastStation = RadioStationCatalog.Stations[0].Id,
                },
            };
            Store.Save(Settings);
        }

        public SettingsFileStore<NexusSettings> Store { get; }
        public NexusSettings Settings { get; }

        /// <summary>What the next launch would read back off disk.</summary>
        public RadioSettings Reload() => new SettingsFileStore<NexusSettings>(Store.Path).Load().Radio;

        public void Dispose() => File.Delete(Store.Path);
    }

    [Fact]
    public async Task PauseAsync_clears_and_persists_the_resume_flag()
    {
        using var temp = new TempRadioSettings();
        using var radio = new RadioPlayerService(temp.Settings, temp.Store);

        await radio.PauseAsync(TestContext.Current.CancellationToken);

        var saved = temp.Reload();
        Assert.False(saved.RadioWasPlaying);
        Assert.True(saved.RadioEnabled); // pausing doesn't turn the feature off
        Assert.False(RadioPlayerService.ShouldResumeOnLaunch(saved));
    }

    [Fact]
    public async Task StopAsync_clears_and_persists_the_resume_flag()
    {
        using var temp = new TempRadioSettings();
        using var radio = new RadioPlayerService(temp.Settings, temp.Store);

        await radio.StopAsync(TestContext.Current.CancellationToken);

        Assert.False(temp.Reload().RadioWasPlaying);
    }

    [Fact]
    public async Task SetEnabledAsync_false_clears_and_persists_the_resume_flag()
    {
        using var temp = new TempRadioSettings();
        using var radio = new RadioPlayerService(temp.Settings, temp.Store);

        await radio.SetEnabledAsync(false, TestContext.Current.CancellationToken);

        var saved = temp.Reload();
        Assert.False(saved.RadioEnabled);
        Assert.False(saved.RadioWasPlaying);
    }

    // Without a native libvlc in the test run these playback calls end in Error — that's fine, they
    // still record the user's intent to listen, which is what's being checked.
    public static TheoryData<string> PlayActions => new() { "play-id", "play-current", "next", "previous", "toggle" };

    [Theory]
    [MemberData(nameof(PlayActions))]
    public async Task Play_actions_set_and_persist_the_resume_flag(string action)
    {
        using var temp = new TempRadioSettings(wasPlaying: false);
        using var radio = new RadioPlayerService(temp.Settings, temp.Store);
        Assert.Equal(RadioPlaybackStatus.Stopped, radio.Snapshot.Status); // so "toggle" resumes

        await (action switch
        {
            "play-id" => radio.PlayAsync(RadioStationCatalog.Stations[1].Id, TestContext.Current.CancellationToken),
            "play-current" => radio.PlayAsync(TestContext.Current.CancellationToken),
            "next" => radio.NextStationAsync(TestContext.Current.CancellationToken),
            "previous" => radio.PreviousStationAsync(TestContext.Current.CancellationToken),
            "toggle" => radio.TogglePlayPauseAsync(TestContext.Current.CancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        });

        Assert.True(temp.Reload().RadioWasPlaying);
    }

    [Theory]
    [InlineData(RadioPlaybackStatus.Playing, RadioToggleAction.Pause)]
    [InlineData(RadioPlaybackStatus.Buffering, RadioToggleAction.Stop)]
    [InlineData(RadioPlaybackStatus.Error, RadioToggleAction.Stop)]
    [InlineData(RadioPlaybackStatus.Paused, RadioToggleAction.Play)]
    [InlineData(RadioPlaybackStatus.Stopped, RadioToggleAction.Play)]
    public void ToggleActionFor_maps_each_status(RadioPlaybackStatus status, RadioToggleAction expected)
        => Assert.Equal(expected, RadioPlayerService.ToggleActionFor(status));

    [Fact]
    public async Task Toggle_on_a_failed_stream_stops_and_clears_the_resume_flag()
    {
        // Review follow-up to #140: a stream that errors must not stay flagged to autoplay, and
        // pressing play/pause on it must cancel it rather than retrying.
        using var temp = new TempRadioSettings(wasPlaying: false);
        using var radio = new RadioPlayerService(temp.Settings, temp.Store);

        await radio.PlayAsync(RadioStationCatalog.Stations[0].Id, TestContext.Current.CancellationToken);
        Assert.Equal(RadioPlaybackStatus.Error, radio.Snapshot.Status); // no native libvlc under test
        Assert.True(temp.Reload().RadioWasPlaying);

        await radio.TogglePlayPauseAsync(TestContext.Current.CancellationToken);

        Assert.Equal(RadioPlaybackStatus.Stopped, radio.Snapshot.Status);
        Assert.False(temp.Reload().RadioWasPlaying);
    }

    [Fact]
    public void Dispose_at_shutdown_keeps_the_resume_flag()
    {
        // Closing the app while the radio plays is exactly the case that *should* resume next launch.
        var settings = new NexusSettings
        {
            Radio = new RadioSettings
            {
                RadioEnabled = true,
                RadioWasPlaying = true,
                RadioLastStation = RadioStationCatalog.Stations[0].Id,
            },
        };
        var radio = new RadioPlayerService(settings);

        radio.Dispose();

        Assert.True(settings.Radio.RadioWasPlaying);
        Assert.True(RadioPlayerService.ShouldResumeOnLaunch(settings.Radio));
    }

    // --- Developer mode suspends the real radio without touching its saved resume intent. ---
    // No native libvlc under test, so the "playing" stream is faked with SetStatusForTest and a
    // resume shows up as a play attempt (Buffering/Playing, or Error when libvlc is missing).

    /// <summary>A radio playing station 0 with a resume-on-launch intent, whose settings file is then deleted so any write shows.</summary>
    private static RadioPlayerService PlayingRadio(TempRadioSettings temp, RadioPlaybackStatus status)
    {
        var radio = new RadioPlayerService(temp.Settings, temp.Store);
        radio.SetStatusForTest(status);
        File.Delete(temp.Store.Path);
        return radio;
    }

    [Theory]
    [InlineData(RadioPlaybackStatus.Playing)]
    [InlineData(RadioPlaybackStatus.Buffering)]
    public async Task Entering_developer_mode_silences_an_audible_stream_but_keeps_and_does_not_persist_the_intent(
        RadioPlaybackStatus status)
    {
        using var temp = new TempRadioSettings();
        using var radio = PlayingRadio(temp, status);

        await radio.SuspendForDeveloperModeAsync(TestContext.Current.CancellationToken);

        Assert.True(radio.IsSuspendedForDeveloperMode);
        Assert.Equal(RadioPlaybackStatus.Stopped, radio.Snapshot.Status);
        Assert.True(temp.Settings.Radio.RadioWasPlaying);   // in-memory intent untouched
        Assert.False(File.Exists(temp.Store.Path));          // and nothing written
    }

    [Fact]
    public async Task Leaving_developer_mode_resumes_a_stream_it_suspended()
    {
        using var temp = new TempRadioSettings();
        using var radio = PlayingRadio(temp, RadioPlaybackStatus.Playing);

        await radio.SuspendForDeveloperModeAsync(TestContext.Current.CancellationToken);
        await radio.ResumeAfterDeveloperModeAsync(TestContext.Current.CancellationToken);

        Assert.False(radio.IsSuspendedForDeveloperMode);
        Assert.NotEqual(RadioPlaybackStatus.Stopped, radio.Snapshot.Status); // a play was attempted
        Assert.Equal(RadioStationCatalog.Stations[0].Id, radio.Snapshot.Station?.Id);
        Assert.True(temp.Settings.Radio.RadioWasPlaying);
        Assert.False(File.Exists(temp.Store.Path));
    }

    [Theory]
    [InlineData(RadioPlaybackStatus.Paused)]
    [InlineData(RadioPlaybackStatus.Stopped)]
    [InlineData(RadioPlaybackStatus.Error)]
    public async Task A_quiet_radio_is_left_alone_on_entering_and_leaving_developer_mode(RadioPlaybackStatus status)
    {
        using var temp = new TempRadioSettings(wasPlaying: status == RadioPlaybackStatus.Error);
        var wasPlaying = temp.Settings.Radio.RadioWasPlaying;
        using var radio = PlayingRadio(temp, status);

        await radio.SuspendForDeveloperModeAsync(TestContext.Current.CancellationToken);
        Assert.False(radio.IsSuspendedForDeveloperMode);
        Assert.Equal(status, radio.Snapshot.Status);

        await radio.ResumeAfterDeveloperModeAsync(TestContext.Current.CancellationToken);
        Assert.Equal(status, radio.Snapshot.Status);   // nothing restarted
        Assert.Equal(wasPlaying, temp.Settings.Radio.RadioWasPlaying);
        Assert.False(File.Exists(temp.Store.Path));
    }

    [Fact]
    public async Task Pausing_or_stopping_during_developer_mode_cancels_the_resume()
    {
        using var temp = new TempRadioSettings();
        using var radio = PlayingRadio(temp, RadioPlaybackStatus.Playing);

        await radio.SuspendForDeveloperModeAsync(TestContext.Current.CancellationToken);
        await radio.SetEnabledAsync(false, TestContext.Current.CancellationToken);             // Settings → Radio off while in dev mode
        await radio.ResumeAfterDeveloperModeAsync(TestContext.Current.CancellationToken);

        Assert.False(radio.IsSuspendedForDeveloperMode);
        Assert.Equal(RadioPlaybackStatus.Stopped, radio.Snapshot.Status);
        Assert.False(temp.Reload().RadioWasPlaying);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("stop")]
    [InlineData("play")]
    public async Task An_explicit_transport_action_during_developer_mode_cancels_the_resume(string action)
    {
        using var temp = new TempRadioSettings();
        using var radio = PlayingRadio(temp, RadioPlaybackStatus.Playing);
        await radio.SuspendForDeveloperModeAsync(TestContext.Current.CancellationToken);

        await (action switch
        {
            "pause" => radio.PauseAsync(TestContext.Current.CancellationToken),
            "stop" => radio.StopAsync(TestContext.Current.CancellationToken),
            "play" => radio.PlayAsync(TestContext.Current.CancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        });
        Assert.False(radio.IsSuspendedForDeveloperMode);

        radio.SetStatusForTest(RadioPlaybackStatus.Stopped); // so a (wrong) resume would show as a play attempt
        await radio.ResumeAfterDeveloperModeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(RadioPlaybackStatus.Stopped, radio.Snapshot.Status);
        Assert.Equal(action == "play", temp.Reload().RadioWasPlaying); // the explicit action's own intent
    }

    [Fact]
    public async Task A_play_still_queued_when_developer_mode_starts_is_suspended_not_started()
    {
        using var temp = new TempRadioSettings(wasPlaying: false);
        using var radio = new RadioPlayerService(temp.Settings, temp.Store);
        Task play, suspend;

        // Hold the queued play back so its status is still Stopped when developer mode comes on.
        lock (radio.TransportGateForTest)
        {
            play = radio.PlayAsync(RadioStationCatalog.Stations[0].Id, TestContext.Current.CancellationToken);
            Assert.Equal(RadioPlaybackStatus.Stopped, radio.Snapshot.Status);
            suspend = radio.SuspendForDeveloperModeAsync(TestContext.Current.CancellationToken);
            Assert.True(radio.IsSuspendedForDeveloperMode);
        }
        await Task.WhenAll(play, suspend);

        Assert.Equal(RadioPlaybackStatus.Stopped, radio.Snapshot.Status); // no start attempted
        Assert.Null(radio.Snapshot.LastError);
        Assert.True(temp.Reload().RadioWasPlaying);                        // the user still wants it

        await radio.ResumeAfterDeveloperModeAsync(TestContext.Current.CancellationToken);
        Assert.NotEqual(RadioPlaybackStatus.Stopped, radio.Snapshot.Status); // now it plays
    }

    [Fact]
    public async Task Re_entering_developer_mode_before_the_resume_starts_suspends_it_again()
    {
        using var temp = new TempRadioSettings();
        using var radio = PlayingRadio(temp, RadioPlaybackStatus.Playing);
        await radio.SuspendForDeveloperModeAsync(TestContext.Current.CancellationToken);
        Task resume, suspend;

        lock (radio.TransportGateForTest)
        {
            resume = radio.ResumeAfterDeveloperModeAsync(TestContext.Current.CancellationToken);   // leave: a play is queued, status still Stopped
            suspend = radio.SuspendForDeveloperModeAsync(TestContext.Current.CancellationToken);   // and straight back in
            Assert.True(radio.IsSuspendedForDeveloperMode);
        }
        await Task.WhenAll(resume, suspend);

        Assert.Equal(RadioPlaybackStatus.Stopped, radio.Snapshot.Status);
        Assert.Null(radio.Snapshot.LastError);
        Assert.True(temp.Settings.Radio.RadioWasPlaying);
        Assert.False(File.Exists(temp.Store.Path));
    }

    [Fact]
    public async Task Closing_the_app_while_suspended_keeps_the_saved_resume_flag()
    {
        using var temp = new TempRadioSettings();
        var radio = new RadioPlayerService(temp.Settings, temp.Store);
        radio.SetStatusForTest(RadioPlaybackStatus.Playing);

        await radio.SuspendForDeveloperModeAsync(TestContext.Current.CancellationToken);
        radio.Dispose();

        var saved = temp.Reload();
        Assert.True(saved.RadioWasPlaying);
        Assert.True(RadioPlayerService.ShouldResumeOnLaunch(saved)); // next launch as if dev mode never happened
    }

    [Fact]
    public async Task Dispose_does_not_hang_when_the_native_teardown_is_wedged()
    {
        // #144: stand in for a LibVLC call stuck behind its event thread by holding the lock the
        // teardown needs on another thread. Dispose must still flush settings and return in bound.
        using var temp = new TempRadioSettings();
        var radio = new RadioPlayerService(temp.Settings, temp.Store, TimeSpan.FromMinutes(1), postSave: null,
            nativeTeardownTimeout: TimeSpan.FromMilliseconds(200));
        await radio.SetVolumeAsync(17, TestContext.Current.CancellationToken);

        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var wedge = new Thread(() =>
        {
            lock (radio.TransportGateForTest) { held.Set(); release.Wait(); }
        }) { IsBackground = true };
        wedge.Start();
        held.Wait(TestContext.Current.CancellationToken);

        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var dispose = Task.Run(radio.Dispose, TestContext.Current.CancellationToken);
            var finished = await Task.WhenAny(dispose, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
            sw.Stop();
            Assert.Same(dispose, finished); // returned despite the wedge
            await dispose;                  // and didn't fault
            // 200 ms bound plus generous CI slack; without the bound it never returns at all.
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"Dispose took {sw.Elapsed}");
        }
        finally
        {
            release.Set();
        }

        Assert.Equal(17, temp.Reload().RadioVolume); // the debounced save still went out
    }

    [Fact]
    public async Task Transport_calls_after_dispose_are_harmless()
    {
        using var temp = new TempRadioSettings();
        var radio = new RadioPlayerService(temp.Settings, temp.Store);
        radio.Dispose();

        await radio.PauseAsync(TestContext.Current.CancellationToken);
        await radio.StopAsync(TestContext.Current.CancellationToken);
        await radio.SetVolumeAsync(30, TestContext.Current.CancellationToken);
        await radio.SetMuteAsync(true, TestContext.Current.CancellationToken);
        await radio.PlayAsync(RadioStationCatalog.Stations[0].Id, TestContext.Current.CancellationToken);

        Assert.Null(radio.Snapshot.LastError);
        Assert.Equal(RadioPlaybackStatus.Stopped, radio.Snapshot.Status); // no engine brought back up
    }

    [Fact]
    public async Task Stopping_forgets_the_song_the_stream_announced()
    {
        using var radio = new RadioPlayerService();
        radio.SetStatusForTest(RadioPlaybackStatus.Playing);
        radio.SetNowPlayingForTest("Artist - Song");
        Assert.Equal("Artist - Song", radio.Snapshot.NowPlaying);

        await radio.StopAsync(TestContext.Current.CancellationToken);

        Assert.Null(radio.Snapshot.NowPlaying);
    }
}
