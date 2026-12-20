using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Nexus.UI.Views;
using VerseNexus.App.ViewModels;
using VerseNexus.App.Views;

namespace VerseNexus.App;

/// <summary>The Avalonia application: builds the main window over <see cref="Program.Services"/>.</summary>
public partial class App : Application
{
    private readonly UiExceptionPolicy _uiExceptions = new();

    /// <inheritdoc />
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var boot = Program.Services;

            // The overlay is a window too: closing the dashboard ends the app and closes the rest.
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            Dispatcher.UIThread.UnhandledException += OnUiThreadUnhandledException;

            var vm = new MainWindowViewModel(boot);
            var window = new MainWindow { DataContext = vm };
            desktop.MainWindow = window;
            // Dispose is idempotent: shutdown reaches both.
            desktop.ShutdownRequested += (_, _) => vm.Dispose();
            desktop.Exit += (_, _) => vm.Dispose();
            vm.Start();

            // First run: say what VerseNexus does with data and ask about the one optional transfer it makes
            // on its own (online lookups). Closing the prompt leaves it unanswered, so it is asked again.
            if (!boot.Settings.CommunityDataPrompted)
                window.Opened += async (_, _) => await PromptCommunityDataAsync(window, boot);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task PromptCommunityDataAsync(Window owner, Bootstrap boot)
    {
        if (await new ConsentWindow(ConsentPrompts.CommunityData).ShowDialog<bool?>(owner) is bool enabled)
            boot.ApplyCommunityDataChoice(enabled);
    }

    /// <summary>
    /// Last line of defence for anything that escapes onto the UI thread: survivable errors are logged and the
    /// app carries on; anything fatal (or a failure that will not stop recurring) ends the process.
    /// </summary>
    private void OnUiThreadUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var swallow = _uiExceptions.ShouldSwallow(e.Exception);
        System.Diagnostics.Trace.TraceError($"UI thread exception ({(swallow ? "handled" : "fatal")}): {e.Exception}");
        e.Handled = swallow;
    }
}
