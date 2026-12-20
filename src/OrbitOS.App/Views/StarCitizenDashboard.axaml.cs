using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using OrbitOS.App.Resources;
using OrbitOS.App.ViewModels;
using OrbitOS.App.Settings;
using Nexus.UI.Views;
using Nexus.UI.Dashboard;
using Nexus.UI.Controls;
using Nexus.Core.Dashboard;

namespace OrbitOS.App.Views;

/// <summary>
/// The Star Citizen dashboard, OrbitOS's main window content. Cards are dragged by their title between
/// masonry columns, and the tab strip has the shared workspace tab menu.
/// </summary>
public partial class StarCitizenDashboard : UserControl
{
    /// <summary>Drag payload: the id of the card being carried.</summary>
    private static readonly DataFormat<string> CardFormat =
        DataFormat.CreateInProcessFormat<string>("orbitos-dashboard-card");

    /// <summary>Creates the view.</summary>
    public StarCitizenDashboard()
    {
        InitializeComponent();

        // Tunnelling: the press has to be seen before the card's own controls get it.
        AddHandler(PointerPressedEvent, OnCardPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DragOverEvent, OnCardDragOver);
        AddHandler(DragDrop.DropEvent, OnCardDrop);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ClearIndicator());
    }

    private StarCitizenViewModel? Vm => DataContext as StarCitizenViewModel;

    private Window? OwnerWindow => TopLevel.GetTopLevel(this) as Window;

    /// <summary>A press on a card's title starts a drag; anywhere else on a card is left to its controls.</summary>
    private async void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is not TextBlock title || !title.Classes.Contains("cardHeader")) return;
        if (CardOf(title) is not { } card) return;

        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(CardFormat, card.Id));
        try
        {
            await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Move);
        }
        finally
        {
            ClearIndicator();
        }
    }

    private void OnCardDragOver(object? sender, DragEventArgs e)
    {
        if (!e.DataTransfer.Contains(CardFormat)) return;
        e.Handled = true;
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
        if (!e.DataTransfer.Contains(CardFormat)) return;
        e.Handled = true;
        ClearIndicator();

        if (e.DataTransfer.TryGetValue(CardFormat) is not { } id) return;
        if (Target(e) is not { } target || Vm is not { } vm) return;

        var before = target.Before is null ? null : CardOf(target.Before)?.Id;
        var rendered = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var child in target.Panel.Children)
            if (CardOf(child) is { } card) rendered[card.Id] = target.Panel.RenderedColumn(child);

        vm.PlaceCard(id, target.Column, before, rendered);
    }

    private (MasonryPanel Panel, int Column, Control? Before)? Target(DragEventArgs e)
    {
        if (CardsPanel is not { } panel) return null;
        var point = e.GetPosition(panel);
        if (point.X < 0 || point.Y < 0 || point.X > panel.Bounds.Width) return null;
        var (column, before) = panel.DropTargetAt(point);
        return (panel, column, before);
    }

    private void ShowIndicator(MasonryPanel panel, Rect bar)
    {
        if (ScDropLine.Parent is not Visual overlay || panel.TranslatePoint(bar.Position, overlay) is not { } origin)
        {
            ClearIndicator();
            return;
        }

        Canvas.SetLeft(ScDropLine, origin.X);
        Canvas.SetTop(ScDropLine, origin.Y);
        ScDropLine.Width = bar.Width;
        ScDropLine.Height = bar.Height;
        ScDropLine.IsVisible = true;
    }

    private void ClearIndicator() => ScDropLine.IsVisible = false;

    private MasonryPanel? CardsPanel => ScCardHost.GetVisualDescendants().OfType<MasonryPanel>().FirstOrDefault();

    /// <summary>Walk out to the card whose template the visual belongs to.</summary>
    private static ScCardViewModel? CardOf(Visual source)
    {
        for (Visual? v = source; v is not null; v = v.GetVisualParent())
            if (v is ContentPresenter { DataContext: ScCardViewModel card } && v.GetVisualParent() is MasonryPanel) return card;
        return null;
    }

    // --- Workspace tab menu. Each item carries its tab id in Tag.

    private static string? TabId(object? sender) => (sender as Control)?.Tag as string;

    private WorkspaceTabViewModel? Tab(object? sender)
        => Vm is { } vm && TabId(sender) is { } id ? vm.WorkspaceTabs.Tabs.FirstOrDefault(t => t.Id == id) : null;

    private async void OnRenameTab(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || Tab(sender) is not { } tab || OwnerWindow is not { } owner) return;
        var name = await Dialogs.PromptAsync(owner, WorkspaceStrings.MenuRename, tab.Name, WorkspaceStrings.RenameOk,
            WorkspaceLayout.MaxNameLength);
        if (name is not null) vm.WorkspaceTabs.Rename(tab.Id, name);
    }

    private async void OnTabCards(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || Tab(sender) is not { } tab || OwnerWindow is not { } owner) return;
        await Dialogs.CardPickerAsync(owner, WorkspaceStrings.CardsTitle(tab.Name), vm.WorkspaceTabs.CardPicker(tab.Id));
    }

    private void OnResetTabCards(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && TabId(sender) is { } id) vm.ResetTabCards(id);
    }

    private async void OnResetAllTabs(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || OwnerWindow is not { } owner) return;
        if (await Dialogs.ConfirmAsync(owner, WorkspaceStrings.ConfirmResetAll)) vm.ResetAllTabs();
    }

    private void OnMoveTabLeft(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && TabId(sender) is { } id) vm.WorkspaceTabs.MoveLeft(id);
    }

    private void OnMoveTabRight(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && TabId(sender) is { } id) vm.WorkspaceTabs.MoveRight(id);
    }

    private async void OnDeleteTab(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || Tab(sender) is not { } tab || OwnerWindow is not { } owner) return;
        if (vm.WorkspaceTabs.Tabs.Count <= 1) return;
        if (await Dialogs.ConfirmAsync(owner, WorkspaceStrings.ConfirmDelete(tab.Name))) vm.WorkspaceTabs.Delete(tab.Id);
    }
}
