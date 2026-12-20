using Avalonia.Controls;

namespace VerseNexus.App.Views;

/// <summary>VerseNexus's main window: a header, the update bar and the Star Citizen dashboard.</summary>
public partial class MainWindow : Window
{
    /// <summary>Creates the window; the view model is set as its <see cref="Avalonia.StyledElement.DataContext"/>.</summary>
    public MainWindow() => InitializeComponent();
}
