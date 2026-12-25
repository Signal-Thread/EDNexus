using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Nexus.UI.Views;
using OrbitOS.App.ViewModels;
using OrbitOS.App.Views;

namespace OrbitOS.App;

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
            Dispatcher.UIThread.UnhandledException += _uiExceptions.Handle;

            var vm = new MainWindowViewModel(boot);
            var window = new MainWindow { DataContext = vm };
            desktop.MainWindow = window;
            // Dispose is idempotent: shutdown reaches both.
            desktop.ShutdownRequested += (_, _) => vm.Dispose();
            desktop.Exit += (_, _) => vm.Dispose();
            vm.Start();

            // First run: say what OrbitOS does with data and ask about the optional transfers it makes on its
            // own (online lookups, crash reports, usage statistics). Closing a prompt leaves it unanswered, so it is
            // asked again; one added in a later version is asked on its own.
            if (!boot.Settings.CommunityDataPrompted || boot.Settings.CrashReportingEnabled is null || boot.Settings.UsageStatsEnabled is null)
                window.Opened += async (_, _) => await PromptConsentAsync(window, boot);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task PromptConsentAsync(Window owner, Bootstrap boot)
    {
        if (!boot.Settings.CommunityDataPrompted
            && await new ConsentWindow(ConsentPrompts.CommunityData).ShowDialog<bool?>(owner) is bool lookups)
            boot.ApplyCommunityDataChoice(lookups);

        if (boot.Settings.CrashReportingEnabled is null
            && await new ConsentWindow(ConsentPrompts.CrashReports).ShowDialog<bool?>(owner) is bool crash)
            boot.ApplyCrashReportingChoice(crash);

        if (boot.Settings.UsageStatsEnabled is null
            && await new ConsentWindow(ConsentPrompts.UsageStats).ShowDialog<bool?>(owner) is bool usage)
            boot.ApplyUsageStatsChoice(usage);
    }
}
