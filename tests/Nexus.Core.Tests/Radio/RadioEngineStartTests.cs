using Nexus.Core.Radio;
using Xunit;

namespace Nexus.Core.Tests.Radio;

/// <summary>
/// Starting the radio brings up the native LibVLC engine, which can be slow or stall. The UI thread
/// reads <see cref="RadioPlayerService.Snapshot"/> on every refresh tick, so the start must never
/// hold the lock that read takes, and a start that hangs must end in an error rather than hang the play.
/// The real engine is replaced by a factory that behaves like a slow or broken native start.
/// </summary>
public class RadioEngineStartTests
{
    private static string StationId => RadioStationCatalog.Stations[0].Id;

    private static RadioPlayerService NewRadio(Func<RadioEngineHandle> factory, TimeSpan startTimeout)
        => new(settings: null, store: null, saveDelay: null, postSave: null,
               nativeTeardownTimeout: TimeSpan.FromMilliseconds(200),
               engineFactory: factory, engineStartTimeout: startTimeout);

    [Fact]
    public async Task The_snapshot_stays_readable_while_the_engine_is_starting()
    {
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var radio = NewRadio(() =>
        {
            started.Set();
            release.Wait(TimeSpan.FromSeconds(30));
            throw new InvalidOperationException("native start finished badly");
        }, startTimeout: TimeSpan.FromSeconds(30));

        var play = radio.PlayAsync(StationId, TestContext.Current.CancellationToken);
        Assert.True(started.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), "the engine start never began");
        try
        {
            // This is what the UI thread does every 250 ms; it must not wait for the native start.
            // Read on a dedicated thread, not the pool: the blocked start already holds a pool thread,
            // and on a busy CI runner a pooled read can sit queued for seconds without ever touching
            // the lock. The start is held for 30 s, so a read blocked on it cannot finish inside 10.
            var read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            new Thread(() => { _ = radio.Snapshot; read.SetResult(); }) { IsBackground = true }.Start();
            await read.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }
        finally
        {
            release.Set();
        }

        await play.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var snapshot = radio.Snapshot;
        Assert.Equal(RadioPlaybackStatus.Error, snapshot.Status);
        Assert.Contains("native start finished badly", snapshot.LastError);
    }

    [Fact]
    public async Task An_engine_start_that_hangs_ends_in_an_error_instead_of_hanging_the_play()
    {
        using var release = new ManualResetEventSlim();
        var radio = NewRadio(() =>
        {
            release.Wait(TimeSpan.FromSeconds(30));
            throw new InvalidOperationException("late failure");
        }, startTimeout: TimeSpan.FromMilliseconds(200));

        try
        {
            await radio.PlayAsync(StationId, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            var snapshot = radio.Snapshot;
            Assert.Equal(RadioPlaybackStatus.Error, snapshot.Status);
            Assert.Contains("did not start", snapshot.LastError);
        }
        finally
        {
            release.Set();
            radio.Dispose();
        }
    }

    [Fact]
    public async Task A_failed_engine_start_is_reported_and_tried_again_on_the_next_play()
    {
        var attempts = 0;
        using var radio = NewRadio(() =>
        {
            Interlocked.Increment(ref attempts);
            throw new DllNotFoundException("libvlc is missing");
        }, startTimeout: TimeSpan.FromSeconds(10));

        await radio.PlayAsync(StationId, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(RadioPlaybackStatus.Error, radio.Snapshot.Status);
        Assert.Contains("libvlc is missing", radio.Snapshot.LastError);

        await radio.PlayAsync(StationId, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(2, attempts);
    }
}
