using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Nexus.Core.Telemetry;

namespace Nexus.UI.Views;

/// <summary>
/// Shows what is waiting for the user (<see cref="UserPrompts"/>) in an app's main window, each with a button to
/// dismiss it. A problem that gets fixed takes its own line down.
/// </summary>
public partial class UserPromptsBar : UserControl
{
    /// <summary>Creates the bar.</summary>
    public UserPromptsBar() => InitializeComponent();

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UserPrompts.Changed += OnChanged;
        Refresh();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        UserPrompts.Changed -= OnChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnChanged() => Dispatcher.UIThread.Post(Refresh);

    private void Refresh() => Prompts.ItemsSource = UserPrompts.Current;

    private void OnDismiss(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: UserPrompt prompt }) UserPrompts.Dismiss(prompt.Key);
    }
}
