using Avalonia.Controls;
using Avalonia.Interactivity;
using Nexus.UI.Services;
using Nexus.UI.Views;
using VerseNexus.App.ViewModels;

namespace VerseNexus.App.Views;

/// <summary>About VerseNexus: version, the independence disclaimer, and the open-source licence list.</summary>
public partial class AboutWindow : Window
{
    /// <summary>VerseNexus's licence catalogue, embedded from Assets/third-party-licenses.json.</summary>
    internal static readonly Uri LicenseCatalog = new("avares://VerseNexus/Assets/third-party-licenses.json");

    /// <summary>The paragraph above the licence list.</summary>
    internal const string OpenSourceIntro =
        "VerseNexus is built on the open-source libraries and community data services below. Thank you to everyone who maintains them.";

    /// <summary>Creates the window.</summary>
    public AboutWindow()
    {
        InitializeComponent();
        AppWindows.UseAppIcon(this);
        VersionLine.Text = "Version " + MainWindowViewModel.AppVersion();
    }

    private void OnOpenSource(object? sender, RoutedEventArgs e)
        => new OpenSourceWindow(ThirdPartyLicenseCatalog.LoadEmbedded(LicenseCatalog), OpenSourceIntro, VerseNexusApp.Disclaimer)
            .ShowDialog(this);

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
