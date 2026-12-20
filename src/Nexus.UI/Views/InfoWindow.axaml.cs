using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Nexus.UI.Views;

/// <summary>A one-button message box: a title and a message.</summary>
public partial class InfoWindow : Window
{
    /// <summary>Create the window; call <see cref="SetText"/> before showing it.</summary>
    public InfoWindow()
    {
        InitializeComponent();
        AppWindows.UseAppIcon(this);
    }

    /// <summary>Set the heading and the message.</summary>
    public void SetText(string title, string message)
    {
        TitleText.Text = title;
        MessageText.Text = message;
    }

    private void OnOk(object? sender, RoutedEventArgs e) => Close();
}
