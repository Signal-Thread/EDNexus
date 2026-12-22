using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexus.Core.Dashboard;
using Nexus.UI.Dashboard;
using Nexus.UI.Resources;

namespace Nexus.UI.Views;

/// <summary>
/// Opens and closes a <see cref="PopOutWindow"/> for each card <see cref="PopOuts"/> says is out, remembers where
/// the user puts them, and adds the "Pop out" / "Dock back" menu to every card's title (right-click, or the menu
/// key anywhere in the card).
/// </summary>
/// <remarks>
/// The windows have no owner: an owned window is minimized with its owner, and the point of a second monitor is to
/// keep the card in view while the dashboard is not. They close with the main window instead, still marked as out.
/// </remarks>
public sealed class PopOutWindows
{
    private const double DefaultHeight = 480;
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1);

    private readonly Window _main;
    private readonly ItemsControl _dashboard;
    private readonly PopOuts _popOuts;
    private readonly string _appName;
    private readonly Func<IStyle>? _cardStyles;
    private readonly Dictionary<DashboardCard, PopOutWindow> _windows = [];
    private readonly DispatcherTimer _saveTimer;

    /// <summary>Attach to an open main window, and open the windows of the cards that are already out.</summary>
    /// <param name="main">The window the dashboard is in.</param>
    /// <param name="dashboard">The dashboard's card host: its templates, data context and "compact" class are used.</param>
    /// <param name="popOuts">Which cards are out.</param>
    /// <param name="appName">Shown in the windows' titles.</param>
    /// <param name="cardStyles">Creates the app's own card styles, once per window; null when it has none.</param>
    public PopOutWindows(Window main, ItemsControl dashboard, PopOuts popOuts, string appName, Func<IStyle>? cardStyles = null)
    {
        _main = main;
        _dashboard = dashboard;
        _popOuts = popOuts;
        _appName = appName;
        _cardStyles = cardStyles;
        _saveTimer = new DispatcherTimer { Interval = SettleTime };
        _saveTimer.Tick += (_, _) => SaveNow();

        popOuts.Changed += Sync;
        popOuts.ActivateRequested += Activate;
        ((INotifyCollectionChanged)dashboard.Classes).CollectionChanged += (_, _) =>
        {
            foreach (var window in _windows.Values) window.SetCompact(IsCompact);
        };
        main.AddHandler(Control.ContextRequestedEvent, OnContextRequested);
        main.Closed += (_, _) => CloseAll();

        foreach (var card in popOuts.Open.ToList()) Open(card, activate: false);
    }

    private bool IsCompact => _dashboard.Classes.Contains("compact");

    private void Sync(DashboardCard card)
    {
        if (card.IsPoppedOut) Open(card, activate: true);
        else if (_windows.TryGetValue(card, out var window)) window.Close();
    }

    private void Activate(DashboardCard card)
    {
        if (!_windows.TryGetValue(card, out var window)) return;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private void Open(DashboardCard card, bool activate)
    {
        var window = new PopOutWindow(card, _dashboard, _cardStyles?.Invoke())
        {
            Title = $"{_appName} — {card.Title}",
            Icon = _main.Icon,
            ShowActivated = activate,
        };
        window.SetCompact(IsCompact);
        Place(window);

        window.AddHandler(Control.ContextRequestedEvent, OnContextRequested);
        window.Closing += (_, e) =>
        {
            Remember(window);
            window.ClosingWithApp |= e.CloseReason is not WindowCloseReason.WindowClosing;
        };
        window.Closed += (_, _) => OnClosed(window);
        window.PositionChanged += (_, _) => SaveSoon(window);
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Layoutable.WidthProperty || e.Property == Layoutable.HeightProperty || e.Property == Window.WindowStateProperty)
                SaveSoon(window);
        };
        // The system may still move or resize the window as it appears (or ignore the position it was given), so
        // only what differs from where it settles is the user's doing.
        window.Opened += (_, _) => DispatcherTimer.RunOnce(() => window.KnownBounds ??= window.CurrentBounds, SettleTime);

        _windows[card] = window;
        window.Show();
    }

    private void Place(PopOutWindow window)
    {
        var saved = _popOuts.Placement(window.Card);
        var width = window.Card.Width + 32;
        // The first time, over the main window, each further window a step along.
        if (saved.Width <= 0 && Screen(_main) is { } screen)
        {
            var step = 48 * (_windows.Count + 1) * screen.Scaling;
            (saved.X, saved.Y, saved.Width, saved.Height) = (_main.Position.X + step, _main.Position.Y + step, width, DefaultHeight);
            (saved.Screen, saved.ScreenX, saved.ScreenY, saved.Scaling) = (screen.Name, screen.X, screen.Y, screen.Scaling);
        }

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        if (WindowPlacement.Fit(saved, Screens(), window.MinWidth, window.MinHeight, width, DefaultHeight) is { } spot)
        {
            // A monitor smaller than the minimum wins over it.
            window.MinWidth = Math.Min(window.MinWidth, spot.Width);
            window.MinHeight = Math.Min(window.MinHeight, spot.Height);
            window.Position = new PixelPoint(spot.X, spot.Y);
            (window.Width, window.Height) = (spot.Width, spot.Height);
        }
        else
        {
            (window.Width, window.Height) = (width, DefaultHeight);
        }
        if (saved.Maximized) window.WindowState = WindowState.Maximized;
    }

    private IEnumerable<ScreenArea> Screens() => _main.Screens.All.Select(Area);

    private static ScreenArea? Screen(Window window)
        => window.Screens.ScreenFromWindow(window) is { } screen ? Area(screen) : null;

    private static ScreenArea Area(Avalonia.Platform.Screen s)
        => new(s.DisplayName, s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height, s.Scaling, s.IsPrimary);

    /// <summary>Copy the window's bounds to its saved placement, unless the user has not touched them.</summary>
    private void Remember(PopOutWindow window)
    {
        var saved = _popOuts.Placement(window.Card);
        var now = window.CurrentBounds;
        // Left where it opened: keep what was saved, which may name a monitor that is only unplugged for now.
        if (window.KnownBounds is not { } last || last == now) return;
        if (window.WindowState == WindowState.Minimized || Screen(window) is not { } screen) return;

        window.KnownBounds = now;
        saved.Maximized = now.Maximized;
        var moved = saved.Screen != screen.Name || saved.ScreenX != screen.X || saved.ScreenY != screen.Y;
        (saved.Screen, saved.ScreenX, saved.ScreenY, saved.Scaling) = (screen.Name, screen.X, screen.Y, screen.Scaling);
        if (!now.Maximized)
            (saved.X, saved.Y, saved.Width, saved.Height) = (now.X, now.Y, now.Width, now.Height);
        else if (moved)
            // Maximized on another monitor: the old bounds would maximize it on the old one.
            (saved.X, saved.Y) = (screen.X, screen.Y);
    }

    private void SaveSoon(PopOutWindow window)
    {
        if (window.KnownBounds is null) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveNow()
    {
        _saveTimer.Stop();
        foreach (var window in _windows.Values) Remember(window);
        _popOuts.Save();
    }

    private void OnClosed(PopOutWindow window)
    {
        _windows.Remove(window.Card);
        if (window.ClosingWithApp) _popOuts.Save();
        else _popOuts.Dock(window.Card);   // the user closed it; nothing to do when docking is what closed it
    }

    private void CloseAll()
    {
        _saveTimer.Stop();
        foreach (var window in _windows.Values.ToList())
        {
            window.ClosingWithApp = true;
            window.Close();
        }
    }

    // --- The card menu. One handler per window rather than a menu in every card template. ---

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (e.Handled || e.Source is not Visual source) return;
        var slot = source.GetSelfAndVisualAncestors().OfType<ContentPresenter>().FirstOrDefault(p => p.DataContext is DashboardCard);
        // Focus may be on the window's card host rather than in the card.
        if (slot is null && sender is PopOutWindow) slot = source.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault(p => p.DataContext is DashboardCard);
        if (slot?.DataContext is not DashboardCard card) return;

        var title = slot.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Classes.Contains("cardHeader"));
        var byPointer = e.TryGetPosition(slot, out var at);
        // By pointer only on the title row: the rest of the card belongs to its own controls.
        if (byPointer && (title?.TranslatePoint(new Point(0, title.Bounds.Height), slot) is not { } below || at.Y > below.Y)) return;

        var menu = new MenuFlyout();
        if (card.IsPoppedOut && sender is not PopOutWindow)
            menu.Items.Add(Item(SharedStrings.ShowPopOut, () => _popOuts.Activate(card)));
        menu.Items.Add(Item(card.IsPoppedOut ? SharedStrings.DockBack : SharedStrings.PopOut, () => _popOuts.Toggle(card)));
        // On the title's row rather than the title, whose letter spacing the menu would inherit.
        menu.ShowAt(title?.Parent as Control ?? slot, showAtPointer: byPointer);
        e.Handled = true;
    }

    private static MenuItem Item(string header, Action run)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => run();
        return item;
    }
}
