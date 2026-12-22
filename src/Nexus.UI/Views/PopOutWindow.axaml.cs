using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Styling;
using Nexus.UI.Dashboard;

namespace Nexus.UI.Views;

/// <summary>
/// One dashboard card in a window of its own: the same live view model, drawn by the dashboard's own templates.
/// <see cref="PopOutWindows"/> opens, places and closes it.
/// </summary>
public partial class PopOutWindow : Window
{
    /// <summary>For the XAML loader.</summary>
    public PopOutWindow() => InitializeComponent();

    /// <summary>Creates a window for <paramref name="card"/>.</summary>
    /// <param name="card">The card to show.</param>
    /// <param name="dashboard">The dashboard's card host, whose templates and data context are used.</param>
    /// <param name="cardStyles">The app's own card styles, or null.</param>
    internal PopOutWindow(DashboardCard card, ItemsControl dashboard, IStyle? cardStyles) : this()
    {
        Card = card;
        if (cardStyles is not null) Styles.Add(cardStyles);
        foreach (var template in dashboard.DataTemplates.Where(t => t is not PoppedOutCardTemplate))
            CardHost.DataTemplates.Add(template);
        CardHost.DataContext = dashboard.DataContext;
        CardHost.ItemsSource = new[] { card };
        // Gives the menu key somewhere to start before anything in the card has been focused.
        Opened += (_, _) => CardHost.Focus();
    }

    /// <summary>The card shown.</summary>
    internal DashboardCard Card { get; } = null!;

    /// <summary>
    /// The bounds the window settled at when it opened, then the last ones saved. Null until it has settled. Bounds
    /// that differ are the user's doing.
    /// </summary>
    internal WindowBounds? KnownBounds { get; set; }

    /// <summary>Set when the window is closing because the app is, not because the user docked the card.</summary>
    internal bool ClosingWithApp { get; set; }

    /// <summary>Draw the card compact or comfortable, as the dashboard does.</summary>
    internal void SetCompact(bool compact) => CardHost.Classes.Set("compact", compact);

    /// <summary>The window's place and size right now.</summary>
    internal WindowBounds CurrentBounds => new(Position.X, Position.Y, Width, Height, WindowState == WindowState.Maximized);
}

/// <summary>A window's place and size, to tell whether the user has moved it.</summary>
internal readonly record struct WindowBounds(int X, int Y, double Width, double Height, bool Maximized);
