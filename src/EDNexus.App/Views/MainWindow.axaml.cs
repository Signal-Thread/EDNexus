using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using EDNexus.App.Resources;
using EDNexus.App.ViewModels;
using EDNexus.Core.Settings;
using Nexus.UI.Views;
using Nexus.UI.Dashboard;
using Nexus.UI.Controls;
using Nexus.Core.Dashboard;

namespace EDNexus.App.Views;

public partial class MainWindow : Window
{
    /// <summary>
    /// Drag payload: the id of the card being carried. In-process, because a dashboard card only
    /// means anything to this window — there is nothing to hand another application.
    /// </summary>
    private static readonly DataFormat<string> CardFormat =
        DataFormat.CreateInProcessFormat<string>("ednexus-dashboard-card");

    public MainWindow()
    {
        InitializeComponent();

        // Tunnelling: the press has to be seen before the card's own controls get it.
        AddHandler(PointerPressedEvent, OnCardPointerPressed, RoutingStrategies.Tunnel);

        AddHandler(DragDrop.DragOverEvent, OnCardDragOver);
        AddHandler(DragDrop.DropEvent, OnCardDrop);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ClearIndicator());
    }

    private PopOutWindows? _popOutWindows;

    /// <inheritdoc />
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        // Not before: placing the windows needs this one's monitor.
        if (_popOutWindows is null && DataContext is MainWindowViewModel vm)
            _popOutWindows = new PopOutWindows(this, CardHost, vm.PopOuts, "EDNexus", () => new CardStyles());
    }

    /// <summary>
    /// A press on a card's title starts a drag. Only the title: everything else on a card is a
    /// control the commander is trying to use, and a dashboard that moves when you click a button
    /// is worse than one that never moves at all.
    /// </summary>
    private async void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is not Visual source) return;
        if (source is not TextBlock title || !title.Classes.Contains("cardHeader")) return;
        if (CardOf(source) is not { } card) return;

        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(CardFormat, card.Id));

        var vm = DataContext as MainWindowViewModel;
        if (vm is not null) vm.IsInteracting = true;   // an automatic mode switch waits for the drop
        try
        {
            await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Move);
        }
        finally
        {
            ClearIndicator();
            if (vm is not null) vm.IsInteracting = false;
        }
    }

    private void OnCardDragOver(object? sender, DragEventArgs e)
    {
        if (Target(e) is not { } target)
        {
            e.DragEffects = DragDropEffects.None;
            ClearIndicator();
            return;
        }

        e.DragEffects = DragDropEffects.Move;
        ShowIndicator(target.Panel, target.Panel.IndicatorFor(target.Column, target.Before));
    }

    private void OnCardDrop(object? sender, DragEventArgs e)
    {
        ClearIndicator();

        if (e.DataTransfer.TryGetValue(CardFormat) is not { } id) return;
        if (Target(e) is not { } target) return;
        if (DataContext is not MainWindowViewModel vm) return;

        var before = target.Before is null ? null : CardOf(target.Before)?.Id;

        // Snapshot where every card is drawn right now, so the ones still packed automatically stay
        // put instead of re-flowing around this drop.
        var rendered = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var child in target.Panel.Children)
        {
            if (CardOf(child) is { } card) rendered[card.Id] = target.Panel.RenderedColumn(child);
        }

        vm.PlaceCard(id, target.Column, before, rendered);
    }

    /// <summary>The panel under the pointer and the slot a drop would take, or null when off it.</summary>
    private (MasonryPanel Panel, int Column, Control? Before)? Target(DragEventArgs e)
    {
        if (!e.DataTransfer.Contains(CardFormat)) return null;
        if (CardsPanel is not { } panel) return null;

        var point = e.GetPosition(panel);
        if (point.X < 0 || point.Y < 0 || point.X > panel.Bounds.Width) return null;

        var (column, before) = panel.DropTargetAt(point);
        return (panel, column, before);
    }

    /// <summary>
    /// Float the drop bar over the cards. The rect arrives in panel space, which scrolls; the
    /// overlay does not, so it has to be translated rather than merely offset.
    /// </summary>
    private void ShowIndicator(MasonryPanel panel, Rect bar)
    {
        if (DropLine.Parent is not Visual overlay ||
            panel.TranslatePoint(bar.Position, overlay) is not { } origin)
        {
            ClearIndicator();
            return;
        }

        Canvas.SetLeft(DropLine, origin.X);
        Canvas.SetTop(DropLine, origin.Y);
        DropLine.Width = bar.Width;
        DropLine.Height = bar.Height;
        DropLine.IsVisible = true;
    }

    private void ClearIndicator() => DropLine.IsVisible = false;

    /// <summary>The masonry panel inside the cards ItemsControl, once it has been templated.</summary>
    private MasonryPanel? CardsPanel => CardHost.GetVisualDescendants().OfType<MasonryPanel>().FirstOrDefault();

    /// <summary>Walk out to the card whose template the visual belongs to.</summary>
    private static CardViewModel? CardOf(Visual source)
    {
        for (Visual? v = source; v is not null; v = v.GetVisualParent())
        {
            if (v is ContentPresenter { DataContext: CardViewModel card }) return card;
        }

        return null;
    }

    // --- Workspace tab menu. Each item carries its tab id in Tag. ---

    private static string? TabId(object? sender) => (sender as Control)?.Tag as string;

    private Workspace? TabWorkspace(object? sender)
        => DataContext is MainWindowViewModel vm && TabId(sender) is { } id
            ? vm.Workspaces.FirstOrDefault(w => w.Id == id) : null;

    private async void OnRenameTab(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || TabWorkspace(sender) is not { } w) return;
        vm.IsInteracting = true;
        try
        {
            var name = await Dialogs.PromptAsync(this, WorkspaceStrings.MenuRename, vm.WorkspaceTabs.DisplayName(w),
                WorkspaceStrings.RenameOk, WorkspaceLayout.MaxNameLength);
            if (name is not null) vm.WorkspaceTabs.Rename(w.Id, name);
        }
        finally { vm.IsInteracting = false; }
    }

    private async void OnTabCards(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || TabWorkspace(sender) is not { } w) return;
        await Dialogs.CardPickerAsync(this, WorkspaceStrings.CardsTitle(vm.WorkspaceTabs.DisplayName(w)),
            vm.WorkspaceTabs.CardPicker(w.Id));
    }

    private void OnMoveTabLeft(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && TabId(sender) is { } id) vm.WorkspaceTabs.MoveLeft(id);
    }

    private void OnMoveTabRight(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && TabId(sender) is { } id) vm.WorkspaceTabs.MoveRight(id);
    }

    private async void OnResetModeCards(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || TabWorkspace(sender) is not { } w) return;
        if (await Dialogs.ConfirmAsync(this, WorkspaceStrings.ConfirmReset(vm.WorkspaceTabs.DisplayName(w))))
            vm.WorkspaceTabs.ResetModeCards(w.Id);
    }

    private async void OnDeleteTab(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || TabWorkspace(sender) is not { } w) return;
        if (vm.Workspaces.Count <= 1) return;
        var name = vm.WorkspaceTabs.DisplayName(w);
        var message = w.ModeId is null ? WorkspaceStrings.ConfirmDelete(name) : WorkspaceStrings.ConfirmDeleteMode(name);
        if (await Dialogs.ConfirmAsync(this, message)) vm.DeleteTab(w.Id);
    }
}
