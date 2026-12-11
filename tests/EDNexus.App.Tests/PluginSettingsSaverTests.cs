using EDNexus.App.Services.Plugins;
using EDNexus.Core.Settings;
using EDNexus.Plugins.Hosting;

namespace EDNexus.App.Tests;

/// <summary>
/// Plugin choices changed during or after the UI loop's shutdown must still reach
/// <c>settings.json</c> (#295): a save posted to a dispatcher that no longer runs work is written on
/// the spot, or by <see cref="PluginService.ShutdownForExit"/> at the latest.
/// </summary>
public sealed class PluginSettingsSaverTests
{
    /// <summary>A UI queue that only runs what is posted when told to (or never, once "shut down").</summary>
    private sealed class FakeUi
    {
        private readonly Queue<Action> _queue = new();
        public bool ShuttingDown { get; set; }
        public int Posted { get; private set; }
        public void Post(Action action) { Posted++; _queue.Enqueue(action); }
        public void RunAll() { while (_queue.TryDequeue(out var a)) a(); }
    }

    private readonly AppSettings _settings = new();
    private readonly FakeUi _ui = new();
    private int _saves;

    private PluginSettingsSaver Saver() => new(_ => _saves++, _ui.Post, () => !_ui.ShuttingDown);

    [Fact]
    public void While_the_UI_loop_runs_saves_are_posted_and_coalesced()
    {
        var saver = Saver();
        saver.Request(_settings);
        saver.Request(_settings);

        Assert.Equal(0, _saves);
        Assert.True(saver.HasPending);
        _ui.RunAll();

        Assert.Equal(1, _saves);   // two posts, one write: the second flush found nothing pending
        Assert.False(saver.HasPending);
    }

    [Fact]
    public void Once_the_UI_loop_is_shutting_down_a_save_is_written_on_the_calling_thread()
    {
        var saver = Saver();
        _ui.ShuttingDown = true;

        saver.Request(_settings);

        Assert.Equal(1, _saves);
        Assert.Equal(0, _ui.Posted);
    }

    [Fact]
    public void Close_writes_a_save_stranded_in_the_UI_queue_and_later_saves_are_synchronous()
    {
        var saver = Saver();
        saver.Request(_settings);          // posted, but the loop never runs it again

        saver.Close();
        Assert.Equal(1, _saves);

        saver.Request(_settings);
        Assert.Equal(2, _saves);
        Assert.Equal(1, _ui.Posted);

        _ui.RunAll();                      // the stranded flush, should it run after all, writes nothing
        Assert.Equal(2, _saves);
    }

    [Fact]
    public void A_dispatcher_that_refuses_work_does_not_lose_the_save()
    {
        var saver = new PluginSettingsSaver(_ => _saves++, _ => throw new InvalidOperationException("dispatcher is gone"));

        saver.Request(_settings);

        Assert.Equal(1, _saves);
    }

    [Fact]
    public void A_failing_save_never_throws()
    {
        var saver = new PluginSettingsSaver(_ => throw new IOException("disk full"), _ui.Post, () => false);

        saver.Request(_settings);   // must not throw
    }

    [Fact]
    public void PluginService_disable_after_ShutdownForExit_is_written_and_a_pending_one_is_flushed_by_it()
    {
        var root = Path.Combine(Path.GetTempPath(), "ednexus-saver-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var service = new PluginService(
                _settings,
                _ => _saves++,
                _ui.Post,
                isSimulated: () => false,
                appVersion: SemanticVersion.Parse("1.0.0"),
                pluginsRoot: root,
                canPostToUi: () => !_ui.ShuttingDown);

            service.SetEnabled("com.example.one", enabled: false);   // posted; the UI loop then stops
            Assert.Equal(0, _saves);
            Assert.True(service.ShutdownForExit(TimeSpan.FromSeconds(10)));
            Assert.Equal(1, _saves);

            service.SetEnabled("com.example.two", enabled: false);   // after exit began: written at once
            Assert.Equal(2, _saves);
            Assert.True(service.Enablement.IsDisabled("com.example.one"));
            Assert.True(service.Enablement.IsDisabled("com.example.two"));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* best effort */ }
        }
    }
}
