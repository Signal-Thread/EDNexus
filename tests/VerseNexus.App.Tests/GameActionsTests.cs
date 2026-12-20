using VerseNexus.App.ViewModels;
using VerseNexus.App.Settings;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using StarCitizen.Telemetry;

namespace VerseNexus.App.Tests;

/// <summary>
/// Developer Terms §4 in code: the app sends a game action only from a command the player triggers (a button),
/// never from telemetry, alerts or timers. The source scan makes that structural; the view-model tests check the
/// Action pad's behaviour with a recording fake.
/// </summary>
public sealed class GameActionsGuardTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EDNexus.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("EDNexus.slnx not found above the test output.");
    }

    private static List<(string File, SyntaxNode Root)> AppSources()
    {
        var src = Path.Combine(RepoRoot(), "src", "VerseNexus.App");
        return Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(f => (f, CSharpSyntaxTree.ParseText(File.ReadAllText(f)).GetRoot()))
            .ToList();
    }

    private static string? InvokedName(InvocationExpressionSyntax call) => call.Expression switch
    {
        MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
        MemberBindingExpressionSyntax b => b.Name.Identifier.Text,
        IdentifierNameSyntax i => i.Identifier.Text,
        _ => null,
    };

    [Fact]
    public void TriggerAsync_is_called_only_from_RelayCommand_handlers_that_nothing_else_calls()
    {
        var sources = AppSources();
        var calls = sources
            .SelectMany(s => s.Root.DescendantNodes().OfType<InvocationExpressionSyntax>().Select(c => (s.File, Call: c)))
            .Where(x => InvokedName(x.Call) == nameof(IScGameActions.TriggerAsync))
            .ToList();

        Assert.NotEmpty(calls); // the Action pad does call it; if this moves, move the guard with it
        var handlers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (file, call) in calls)
        {
            var method = call.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
            Assert.True(method is not null && call.Ancestors().All(a => a is not (LambdaExpressionSyntax or LocalFunctionStatementSyntax)),
                $"{Path.GetFileName(file)}: TriggerAsync must be called directly in a [RelayCommand] method, not in a lambda or local function.");
            Assert.True(method!.AttributeLists.SelectMany(l => l.Attributes).Any(a => a.Name.ToString() is "RelayCommand" or "RelayCommandAttribute"),
                $"{Path.GetFileName(file)}: {method.Identifier.Text} sends a game action but is not a [RelayCommand] handler.");
            handlers.Add(method.Identifier.Text);
        }

        // Nothing calls a handler directly, nor executes its command from code: only a bound button can.
        var commands = handlers.Select(h => (h.EndsWith("Async", StringComparison.Ordinal) ? h[..^5] : h) + "Command").ToHashSet(StringComparer.Ordinal);
        foreach (var (file, root) in sources)
        {
            foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
                Assert.False(InvokedName(call) is { } n && handlers.Contains(n), $"{Path.GetFileName(file)} calls {InvokedName(call)} directly.");
            foreach (var name in root.DescendantNodes().OfType<IdentifierNameSyntax>())
                Assert.False(commands.Contains(name.Identifier.Text), $"{Path.GetFileName(file)} uses {name.Identifier.Text} from code.");
        }
    }

    [Fact]
    public void Only_the_Action_pad_view_model_and_its_developer_sample_know_the_action_client()
    {
        var allowed = new[] { "StarCitizenViewModel.Actions.cs", "ScSampleGameActions.cs" };
        foreach (var (file, root) in AppSources())
        {
            if (allowed.Contains(Path.GetFileName(file))) continue;
            var names = root.DescendantNodes().OfType<IdentifierNameSyntax>().Select(n => n.Identifier.Text).ToHashSet(StringComparer.Ordinal);
            Assert.False(names.Overlaps(["ScGameActions", "IScGameActions", "TriggerAsync"]),
                $"{Path.GetFileName(file)} reaches the game action client; keep it in StarCitizenViewModel.Actions.cs.");
        }
    }
}

/// <summary>The Action pad card, with a recording fake instead of the game.</summary>
public sealed class ActionPadTests
{
    private sealed class FakeActions : IScGameActions
    {
        public int Lists;
        public List<string> Triggers { get; } = new();
        public ScActionOutcome Outcome { get; set; } = ScActionOutcome.Ok;

        public Task<ScActionList> ListAsync(CancellationToken ct = default)
        {
            Lists++;
            return Task.FromResult(new ScActionList(ScActionOutcome.Ok,
                [new ScTriggerableAction("v_lights", "vehicle", false), new ScTriggerableAction("v_toggle_landing_system", "vehicle", false)], null));
        }

        public Task<ScActionResult> TriggerAsync(string actionName, uint? holdMs = null, CancellationToken ct = default)
        {
            Triggers.Add(actionName);
            return Task.FromResult(new ScActionResult(actionName, Outcome, ScGameActions.Describe(Outcome, null)));
        }
    }

    private static (StarCitizenViewModel Vm, VerseNexusSettings Settings, FakeActions Fake) Create(bool enabled)
    {
        var settings = new VerseNexusSettings { GameActionsEnabled = enabled };
        var fake = new FakeActions();
        var vm = new StarCitizenViewModel(() => settings, devMode: () => true) { GameActionsFactory = () => fake };
        return (vm, settings, fake);
    }

    [Fact]
    public void Off_by_default_the_card_is_hidden_and_the_game_is_never_asked()
    {
        Assert.False(new VerseNexusSettings().GameActionsEnabled);
        var (vm, _, fake) = Create(enabled: false);
        using var _ = vm;
        vm.Start();
        for (var i = 0; i < 5; i++) { vm.ShuffleCommand.Execute(null); vm.Refresh(); }

        Assert.False(vm.AllCards.Single(c => c.Id == "sc.actions").IsShown);
        Assert.Equal(0, fake.Lists);
        Assert.Empty(fake.Triggers);
    }

    [Fact]
    public void Telemetry_updates_load_the_list_once_but_never_press_anything()
    {
        var (vm, settings, fake) = Create(enabled: true);
        using var _ = vm;
        settings.ActionPad.AddRange(["v_lights", "v_toggle_landing_system"]);
        vm.Start();
        for (var i = 0; i < 20; i++) { vm.ShuffleCommand.Execute(null); vm.Refresh(); }

        Assert.True(vm.AllCards.Single(c => c.Id == "sc.actions").IsShown);
        Assert.Equal(1, fake.Lists);
        Assert.Empty(fake.Triggers);
        Assert.Equal(["v_lights", "v_toggle_landing_system"], vm.PadButtons.Select(b => b.Name));
        Assert.Equal("Landing gear", vm.PadButtons[1].Label);
    }

    [Fact]
    public async Task Picking_an_action_saves_it_and_clicking_its_button_presses_it_once()
    {
        var (vm, settings, fake) = Create(enabled: true);
        using var _ = vm;
        vm.Start();
        vm.Refresh();

        vm.ToggleEditPadCommand.Execute(null);
        vm.ActionChoices.Single(c => c.Name == "v_lights").IsPinned = true;
        Assert.Equal(["v_lights"], settings.ActionPad);
        var button = Assert.Single(vm.PadButtons);

        await vm.PressActionCommand.ExecuteAsync(button);
        Assert.Equal(["v_lights"], fake.Triggers);
        Assert.Contains("Lights: Done.", vm.ActionStatus);

        fake.Outcome = ScActionOutcome.Filtered;
        await vm.PressActionCommand.ExecuteAsync(button);
        Assert.Contains("blocking", vm.ActionStatus);

        vm.ActionChoices.Single(c => c.Name == "v_lights").IsPinned = false;
        Assert.Empty(settings.ActionPad);
        Assert.Empty(vm.PadButtons);
    }

    [Fact]
    public async Task A_saved_button_the_running_game_does_not_offer_is_shown_unavailable()
    {
        var (vm, settings, fake) = Create(enabled: true);
        using var _ = vm;
        settings.ActionPad.AddRange(["v_lights", "v_gone_in_this_patch"]);
        vm.Start();
        vm.Refresh();

        Assert.True(vm.PadButtons[0].IsAvailable);
        Assert.False(vm.PadButtons[1].IsAvailable);
        await vm.PressActionCommand.ExecuteAsync(vm.PadButtons[0]);
        Assert.Equal(["v_lights"], fake.Triggers);
    }

    [Fact]
    public void Turning_the_setting_off_hides_the_card_and_drops_the_list()
    {
        var (vm, settings, _) = Create(enabled: true);
        using var __ = vm;
        vm.Start();
        vm.Refresh();
        Assert.NotEmpty(vm.ActionChoices);

        settings.GameActionsEnabled = false;
        vm.Refresh();

        Assert.False(vm.AllCards.Single(c => c.Id == "sc.actions").IsShown);
        Assert.Empty(vm.ActionChoices);
    }
}
