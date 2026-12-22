using EDNexus.Cli;
using SignalThread.Elite.Journal;
using EDNexus.Core.Settings;
using EDNexus.Core.State;
using EDNexus.Plugins.Hosting;
using EDNexus.Plugins.Hosting.Tests;

namespace EDNexus.Cli.Tests;

public sealed class PluginHarnessTests : IDisposable
{
    private static readonly SemanticVersion App = SemanticVersion.Parse("1.0.0");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ednexus-cli-tests-" + Guid.NewGuid().ToString("N"));
    private readonly JournalEventBus _bus = new();

    public PluginHarnessTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    private readonly StringWriter _warnings = new();

    /// <summary>A harness as <c>--trust-plugins</c> runs it (every declared capability), unless <paramref name="options"/> says otherwise.</summary>
    private PluginHarness Harness(string? root = null, string? single = null, PluginHarnessOptions? options = null)
        => new(_bus, new CommanderState(), root, single, App, options ?? new PluginHarnessOptions { TrustAllDeclared = true, Warnings = _warnings });

    /// <summary>A harness as a bare <c>--plugins</c> runs it: the app's choices in <paramref name="settings"/>, read-only.</summary>
    private PluginHarness AppConsentHarness(AppSettings settings, bool realData = false)
        => Harness(_root, options: new PluginHarnessOptions { AppSettings = settings, UseRealPluginData = realData, Warnings = _warnings });

    private static string Summary(PluginHarness harness)
    {
        var w = new StringWriter();
        harness.PrintSummary(w);
        return w.ToString();
    }

    /// <summary>Installs a compiled plugin <paramref name="id"/> in folder <paramref name="id"/> under <paramref name="root"/>.</summary>
    private static string Install(string root, string id, string ns, string capabilities = "\"events\"", string initBody = "", string extraMembers = "")
        => TestPlugins.WriteFolder(root, id,
            TestPlugins.Manifest(id, ns + ".dll", ns + ".Plugin", capabilities: capabilities),
            (ns + ".dll", TestPlugins.Compile(ns, TestPlugins.PluginSource(ns, initBody: initBody, extraMembers: extraMembers))));

    private void PublishEvents(int count)
    {
        for (var i = 0; i < count; i++)
        {
            Assert.True(JournalEntry.TryParse($$"""{"timestamp":"2026-09-26T10:00:0{{i % 10}}Z","event":"Music","MusicTrack":"T{{i}}"}""", false, out var entry));
            _bus.Publish(entry);
        }
    }

    [Fact]
    public void Empty_plugins_root_reports_no_plugins()
    {
        using var harness = Harness(_root);
        harness.Load();
        Assert.Contains("No plugins found.", Summary(harness));
        Assert.Empty(harness.Problems);
    }

    [Fact]
    public void Broken_plugin_folder_is_reported_as_a_problem()
    {
        Directory.CreateDirectory(Path.Combine(_root, "com.example.broken"));
        using var harness = Harness(_root);
        harness.Load();
        Assert.Contains("com.example.broken", Summary(harness));
        Assert.Contains(harness.Problems, p => p.Contains("com.example.broken") && p.Contains(nameof(PluginLoadStatus.Rejected)));
    }

    [Fact]
    public void Single_plugin_folder_that_does_not_exist_throws_clearly()
    {
        Assert.Throws<DirectoryNotFoundException>(() => Harness(single: Path.Combine(_root, "missing")));
    }

    [Fact]
    public void Single_plugin_folder_rejects_a_filesystem_root_and_leaves_no_scratch_dir()
    {
        var before = Directory.GetDirectories(Path.GetTempPath(), "ednexus-cli-plugin-*").Length;
        Assert.Throws<ArgumentException>(() => Harness(single: Path.GetPathRoot(_root)));
        Assert.Equal(before, Directory.GetDirectories(Path.GetTempPath(), "ednexus-cli-plugin-*").Length);
    }

    [Fact]
    public void Loaded_plugin_counts_events_and_reports_clean()
    {
        Install(_root, "com.example.counter", "CounterPlugin", initBody: "context.Events.SubscribeAny(e => { });");
        using var harness = Harness(_root);
        var report = harness.Load();
        Assert.Equal(PluginLoadStatus.Loaded, Assert.Single(report!.Plugins).Status);

        PublishEvents(5);
        Assert.True(harness.Drain(TimeSpan.FromSeconds(10)));

        Assert.Contains("5 seen", Summary(harness));
        Assert.Empty(harness.Problems);
    }

    [Fact]
    public void Trusted_capabilities_are_granted_as_declared_and_storage_is_the_real_sandboxed_backend()
    {
        Install(_root, "com.example.granted", "GrantedPlugin", "\"events\",\"storage\"",
            initBody: "context.Storage.SetString(\"k\", \"v\"); context.Storage.SetString(\"gone\", \"x\"); context.Storage.Remove(\"gone\");");
        // Declares only events: touching storage must be refused, so the plugin fails to initialise.
        Install(_root, "com.example.denied", "DeniedPlugin", "\"events\"",
            initBody: "context.Storage.SetString(\"k\", \"v\");");
        // The real backend's key rules apply (the old in-memory stub would have accepted this key).
        Install(_root, "com.example.badkey", "BadKeyPlugin", "\"events\",\"storage\"",
            initBody: "context.Storage.SetString(\"not a valid key!\", \"v\");");
        using var harness = Harness(_root, options: new PluginHarnessOptions { TrustAllDeclared = true, UseRealPluginData = true, Warnings = _warnings });
        var report = harness.Load()!;

        Assert.Equal(PluginLoadStatus.Loaded, report.Plugins.Single(p => p.FolderName == "com.example.granted").Status);
        Assert.Equal(PluginLoadStatus.Failed, report.Plugins.Single(p => p.FolderName == "com.example.denied").Status);
        Assert.Equal(PluginLoadStatus.Failed, report.Plugins.Single(p => p.FolderName == "com.example.badkey").Status);
        var text = Summary(harness);
        Assert.Contains("2 write(s), 1 remove(s) (real sandboxed storage", text);
        Assert.DoesNotContain("in-memory stub", text);
        Assert.Contains(harness.Problems, p => p.Contains("com.example.denied"));
        // The value really reached the plugin's data folder under the plugins root.
        var data = Path.Combine(_root, "com.example.granted", "data");
        Assert.True(Directory.Exists(data));
        Assert.NotEmpty(Directory.GetFiles(data, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void By_default_storage_goes_to_a_scratch_data_root_never_the_plugins_folder_and_is_removed()
    {
        Install(_root, "com.example.scratch", "ScratchPlugin", "\"events\",\"storage\"",
            initBody: "context.Storage.SetString(\"k\", \"v\");");
        using var harness = Harness(_root);
        var scratch = harness.ScratchDataRoot!;
        Assert.Equal(PluginLoadStatus.Loaded, Assert.Single(harness.Load()!.Plugins).Status);

        Assert.NotEmpty(Directory.GetFiles(Path.Combine(scratch, "com.example.scratch", "data")));
        // The app's copy's data folder is untouched.
        Assert.False(Directory.Exists(Path.Combine(_root, "com.example.scratch", "data")));
        Assert.Contains("scratch data root, removed on exit", Summary(harness));
        harness.Dispose();
        Assert.False(Directory.Exists(scratch));
    }

    [Fact]
    public void Without_trust_a_plugin_the_app_has_not_approved_is_denied_and_runs_no_code()
    {
        Install(_root, "com.example.unapproved", "UnapprovedPlugin");
        using var harness = AppConsentHarness(new AppSettings());
        var report = harness.Load()!;

        Assert.Equal(PluginLoadStatus.Denied, Assert.Single(report.Plugins).Status);
        Assert.Contains(harness.Problems, p => p.Contains("com.example.unapproved") && p.Contains("--trust-plugins"));
        Assert.Contains("hint    : not approved in the app", Summary(harness));
        Assert.DoesNotContain("--trust-plugins:", _warnings.ToString());
    }

    [Fact]
    public void Without_trust_the_apps_grant_is_honoured_with_exactly_the_granted_capabilities_and_nothing_is_saved()
    {
        // Declares storage too, but the commander granted only events: touching storage is refused.
        var dir = Install(_root, "com.example.approved", "ApprovedPlugin", "\"events\",\"storage\"",
            initBody: "context.Events.SubscribeAny(e => { }); try { context.Storage.SetString(\"k\", \"v\"); } catch (System.Exception) { context.Log.Info(\"storage refused\"); }");
        var settings = new AppSettings();
        var saves = 0;
        new AppSettingsPluginGrantStore(settings, _ => saves++).Grant(dir, ["events"]);
        saves = 0;
        var before = System.Text.Json.JsonSerializer.Serialize(settings);

        using var harness = AppConsentHarness(settings);
        Assert.Equal(PluginLoadStatus.Loaded, Assert.Single(harness.Load()!.Plugins).Status);
        PublishEvents(2);
        Assert.True(harness.Drain(TimeSpan.FromSeconds(10)));

        var text = Summary(harness);
        Assert.Contains("2 seen", text);
        Assert.Contains("0 write(s)", text);
        Assert.Contains("the app's grants and disabled flags (read-only)", text);
        Assert.Empty(harness.Problems);
        // The harness changed nothing in the settings it was handed.
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(settings));
    }

    [Fact]
    public void Without_trust_a_plugin_disabled_in_the_app_is_not_loaded_and_is_not_a_strict_problem()
    {
        var dir = Install(_root, "com.example.off", "OffPlugin");
        var settings = new AppSettings();
        new AppSettingsPluginGrantStore(settings, _ => { }).Grant(dir, ["events"]);
        new AppSettingsPluginEnablementStore(settings, _ => { }).SetDisabled("com.example.off", true);

        using var harness = AppConsentHarness(settings);
        Assert.Equal(PluginLoadStatus.Disabled, Assert.Single(harness.Load()!.Plugins).Status);
        Assert.Empty(harness.Problems);
    }

    [Fact]
    public void Trust_ignores_the_apps_disabled_flag_and_warns_before_any_plugin_code_runs()
    {
        // The constructor throws, so if the network warning were written once the plugin had been
        // built (as it used to be, from the context factory) it would never appear.
        Install(_root, "com.example.netctor", "NetCtorPlugin", "\"events\",\"network\"");
        var ctorThrows = Path.Combine(_root, "com.example.ctor");
        TestPlugins.WriteFolder(_root, "com.example.ctor",
            TestPlugins.Manifest("com.example.ctor", "CtorPlugin.dll", "CtorPlugin.Plugin", capabilities: "\"state\",\"network\""),
            ("CtorPlugin.dll", TestPlugins.Compile("CtorPlugin", TestPlugins.PluginSource("CtorPlugin", ctorBody: "throw new System.InvalidOperationException(\"ctor\");"))));
        var settings = new AppSettings();
        new AppSettingsPluginEnablementStore(settings, _ => { }).SetDisabled("com.example.netctor", true);

        using var harness = Harness(_root, options: new PluginHarnessOptions { AppSettings = settings, TrustAllDeclared = true, Warnings = _warnings });
        Assert.Contains("--trust-plugins:", _warnings.ToString());   // written at construction, before Load
        var report = harness.Load()!;

        Assert.Equal(PluginLoadStatus.Loaded, report.Plugins.Single(p => p.FolderName == "com.example.netctor").Status);
        Assert.Equal(PluginLoadStatus.Failed, report.Plugins.Single(p => p.FolderName == "com.example.ctor").Status);
        var warnings = _warnings.ToString();
        Assert.Contains("'com.example.netctor' runs with network and events/state", warnings);
        Assert.Contains("'com.example.ctor' runs with network and events/state", warnings);
        Assert.True(Directory.Exists(ctorThrows));
    }

    [Fact]
    public void Single_plugin_storage_goes_to_the_scratch_copy_and_never_to_the_source_folder()
    {
        Install(_root, "com.example.solo", "SoloPlugin", "\"events\",\"storage\"",
            initBody: "context.Storage.SetString(\"k\", \"v\");");
        // `using`, so a failing assertion below cannot leak the scratch copy; Dispose is idempotent,
        // so the explicit one is how the removal itself is asserted.
        using var harness = Harness(single: Path.Combine(_root, "com.example.solo"));
        var scratch = harness.ScratchRoot!;
        harness.Load();

        Assert.True(Directory.Exists(Path.Combine(scratch, "com.example.solo", "data")));
        Assert.False(Directory.Exists(Path.Combine(_root, "com.example.solo", "data")));
        Assert.Contains("scratch copy, removed on exit", Summary(harness));
        harness.Dispose();
        Assert.False(Directory.Exists(scratch));
    }

    [Fact]
    public void Handler_errors_are_reported_and_counted()
    {
        Install(_root, "com.example.thrower", "ThrowerPlugin",
            initBody: "context.Events.SubscribeAny(e => throw new System.InvalidOperationException(\"bad handler\"));");
        using var harness = Harness(_root);
        harness.Load();

        PublishEvents(3);
        Assert.True(harness.Drain(TimeSpan.FromSeconds(10)));

        var text = Summary(harness);
        Assert.Contains("errors  : 3", text);
        Assert.Contains("bad handler", text);
        Assert.Contains(harness.Problems, p => p.Contains("com.example.thrower") && p.Contains("3 error(s)"));
    }

    [Fact]
    public void Initialize_failure_is_reported_as_failed()
    {
        Install(_root, "com.example.boom", "BoomPlugin", initBody: "throw new System.InvalidOperationException(\"init exploded\");");
        using var harness = Harness(_root);
        var report = harness.Load()!;

        Assert.Equal(PluginLoadStatus.Failed, Assert.Single(report.Plugins).Status);
        Assert.Contains("init exploded", Summary(harness));
        Assert.Contains(harness.Problems, p => p.Contains("Failed"));
    }

    [Fact]
    public void Drain_returns_false_when_a_handler_outlasts_the_timeout()
    {
        Install(_root, "com.example.slow", "SlowPlugin",
            initBody: "context.Events.SubscribeAny(e => System.Threading.Thread.Sleep(400));");
        using var harness = Harness(_root);
        harness.Load();

        PublishEvents(6);
        Assert.False(harness.Drain(TimeSpan.FromMilliseconds(200)));
        Assert.Contains(harness.Problems, p => p.Contains("drain timed out"));
    }

    [Fact]
    public void Single_plugin_folder_loads_only_that_plugin_and_never_scans_siblings()
    {
        Install(_root, "com.example.one", "OnePlugin", initBody: "context.Events.SubscribeAny(e => { });");
        Install(_root, "com.example.two", "TwoPlugin", initBody: "context.Events.SubscribeAny(e => { });");
        using var harness = Harness(single: Path.Combine(_root, "com.example.one"));
        var report = harness.Load()!;

        Assert.Equal("com.example.one", Assert.Single(report.Plugins).FolderName);
        PublishEvents(2);
        Assert.True(harness.Drain(TimeSpan.FromSeconds(10)));
        var text = Summary(harness);
        Assert.Contains("com.example.one", text);
        Assert.DoesNotContain("com.example.two", text);
        Assert.Contains("2 seen", text);
    }

    [Fact]
    public void Dispose_removes_the_scratch_copy_and_is_idempotent()
    {
        Install(_root, "com.example.one", "OnePlugin");
        var harness = Harness(single: Path.Combine(_root, "com.example.one"));
        var scratch = harness.ScratchRoot!;
        harness.Load();
        Assert.True(Directory.Exists(scratch));

        harness.Dispose();
        harness.Dispose();

        Assert.False(Directory.Exists(scratch));
        Assert.True(Directory.Exists(Path.Combine(_root, "com.example.one")));
    }

    [Fact]
    public void Plugin_text_is_stripped_of_control_characters_and_capped()
    {
        Assert.Equal("a  b", PluginHarness.SanitizeText("a\u001b\nb"));
        var capped = PluginHarness.SanitizeText(new string('x', 5000));
        Assert.True(capped.Length < 600);
        Assert.EndsWith("...", capped);
    }
}
