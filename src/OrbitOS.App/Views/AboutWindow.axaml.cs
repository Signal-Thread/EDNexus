using Avalonia.Controls;
using Avalonia.Interactivity;
using Nexus.UI.Services;
using Nexus.UI.Views;
using OrbitOS.App.ViewModels;

namespace OrbitOS.App.Views;

/// <summary>About OrbitOS: version, the independence disclaimer, and the open-source licence list.</summary>
public partial class AboutWindow : Window
{
    /// <summary>OrbitOS's licence catalogue, embedded from Assets/third-party-licenses.json.</summary>
    internal static readonly Uri LicenseCatalog = new("avares://OrbitOS/Assets/third-party-licenses.json");

    /// <summary>The paragraph above the licence list.</summary>
    internal const string OpenSourceIntro =
        "OrbitOS is built on the open-source libraries and community data services below. Thank you to everyone who maintains them.";

    /// <summary>Creates the window.</summary>
    public AboutWindow()
    {
        InitializeComponent();
        AppWindows.UseAppIcon(this);
        VersionLine.Text = "Version " + MainWindowViewModel.AppVersion();
    }

    private void OnOpenSource(object? sender, RoutedEventArgs e)
        => new OpenSourceWindow(ThirdPartyLicenseCatalog.LoadEmbedded(LicenseCatalog), OpenSourceIntro, OrbitOSApp.Disclaimer)
            .ShowDialog(this);

    private void OnSendFeedback(object? sender, RoutedEventArgs e) => FeedbackPrompt.Create().ShowDialog(this);

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
