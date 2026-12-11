using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using EDNexus.App.Resources;
using EDNexus.App.ViewModels;

namespace EDNexus.App.Views;

/// <summary>
/// Small modal dialogs built in code: confirm, text prompt and the per-tab card picker. Colours come
/// from the theme dictionary (never literals); sizes grow with their text, so translations fit.
/// </summary>
public static class Dialogs
{
    private static IBrush Brush(string key)
        => Application.Current?.TryFindResource(key, out var value) == true && value is IBrush b ? b : Brushes.Transparent;

    private static Window Shell(string title, Control body)
        => new()
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            MinWidth = 320,
            MaxWidth = 560,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("Surface100"),
            Content = new Border { Padding = new Thickness(20), Child = body },
        };

    private static StackPanel Buttons(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        foreach (var b in buttons)
        {
            b.Background = Brush("SurfaceRaised");
            b.Foreground = Brush("Ink");
            b.Padding = new Thickness(14, 6);
            row.Children.Add(b);
        }
        return row;
    }

    private static TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brush("Ink"), FontSize = 13 };

    /// <summary>Ask a yes/no question. True when the commander confirms.</summary>
    public static async Task<bool> ConfirmAsync(Window owner, string message)
    {
        var ok = new Button { Content = WorkspaceStrings.Confirm, IsDefault = true };
        var cancel = new Button { Content = WorkspaceStrings.Cancel, IsCancel = true };
        var panel = new StackPanel();
        panel.Children.Add(Text(message));
        panel.Children.Add(Buttons(cancel, ok));
        var dialog = Shell(WorkspaceStrings.Confirm, panel);
        ok.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        return await dialog.ShowDialog<bool>(owner);
    }

    /// <summary>Ask for a line of text. Null when cancelled or left blank.</summary>
    public static async Task<string?> PromptAsync(Window owner, string title, string initial, string okText, int maxLength)
    {
        var box = new TextBox { Text = initial, MaxLength = maxLength, MinWidth = 280, Background = Brush("SurfaceField"), Foreground = Brush("Ink"), BorderBrush = Brush("CardBorder") };
        var ok = new Button { Content = okText, IsDefault = true };
        var cancel = new Button { Content = WorkspaceStrings.Cancel, IsCancel = true };
        var panel = new StackPanel();
        panel.Children.Add(box);
        panel.Children.Add(Buttons(cancel, ok));
        var dialog = Shell(title, panel);
        ok.Click += (_, _) => dialog.Close(box.Text);
        cancel.Click += (_, _) => dialog.Close(null);
        dialog.Opened += (_, _) => { box.Focus(); box.SelectAll(); };
        var result = await dialog.ShowDialog<string?>(owner);
        return string.IsNullOrWhiteSpace(result) ? null : result.Trim();
    }

    /// <summary>Show the card picker; each tick applies at once, so the dialog only needs closing.</summary>
    public static async Task CardPickerAsync(Window owner, string title, IReadOnlyList<CardPickerItemViewModel> items)
    {
        var list = new ItemsControl
        {
            ItemsSource = items,
            ItemTemplate = new FuncDataTemplate<CardPickerItemViewModel>((_, _) =>
            {
                var box = new CheckBox { Foreground = Brush("Ink"), Margin = new Thickness(0, 2) };
                box.Bind(ContentControl.ContentProperty, new Binding(nameof(CardPickerItemViewModel.Title)));
                box.Bind(ToggleButton.IsCheckedProperty, new Binding(nameof(CardPickerItemViewModel.IsMember)) { Mode = BindingMode.TwoWay });
                return box;
            }),
        };
        var close = new Button { Content = WorkspaceStrings.Confirm, IsDefault = true, IsCancel = true };
        var panel = new StackPanel();
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 480 });
        panel.Children.Add(Buttons(close));
        var dialog = Shell(title, panel);
        close.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
    }
}
