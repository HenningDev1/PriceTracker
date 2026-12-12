using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using PriceTracker.Wishlists.ViewModels;

namespace PriceTracker.Wishlists.Views;

public partial class WishlistView : UserControl
{
    public WishlistView()
    {
        InitializeComponent();
        SearchBox.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
        SearchBox.GotFocus += (_, _) =>
        {
            if (DataContext is WishlistViewModel { Search: { Results.Count: > 0, IsOpen: false } s } && s.Query.Trim().Length >= 2) s.IsOpen = true;
        };

        // Ranking: press a rank number and drag it up or down; a click without moving opens its menu
        AddHandler(PointerPressedEvent, OnRankPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnRankMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnRankReleased, RoutingStrategies.Tunnel);
        AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Bubble);
    }

    private WishlistViewModel? Vm => DataContext as WishlistViewModel;

    private async void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm?.Search is not { } s) return;
        switch (e.Key)
        {
            case Key.Down: s.MoveHighlight(+1); e.Handled = true; break;
            case Key.Up: s.MoveHighlight(-1); e.Handled = true; break;
            case Key.Escape when s.IsOpen: s.Close(); e.Handled = true; break;
            case Key.Escape when s.HasTarget: s.Target = null; e.Handled = true; break;
            case Key.Enter:
                e.Handled = true;
                await s.AddHighlightedAsync();
                break;
        }
    }

    private void OnListLayout(object? sender, RoutedEventArgs e) => SetLayout("List");
    private void OnGridLayout(object? sender, RoutedEventArgs e) => SetLayout("Grid");

    private void SetLayout(string layout)
    {
        if (Vm is not { } vm) return;
        vm.Decor.Layout = layout;
        vm.RaiseDecor();
    }

    // ------------------------------------------------------------------ drag to rank

    private Border? _handle;
    private EntryViewModel? _dragItem;
    private Point _pressedAt;
    private bool _dragging;

    private static Border? RankHandleAt(object? source)
        => (source as Visual)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("rankHandle"));

    private void OnRankPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (RankHandleAt(e.Source) is not { DataContext: EntryViewModel item } handle) return;
        _handle = handle;
        _dragItem = item;
        _dragging = false;
        _pressedAt = e.GetPosition(this);
        // Capture on the list itself: the item's own container is re-created while it moves
        e.Pointer.Capture(this);
        e.Handled = true; // don't let the grid card's button open the shop
    }

    private void OnRankMoved(object? sender, PointerEventArgs e)
    {
        if (_dragItem is null || Vm is not { } vm) return;
        var pos = e.GetPosition(this);
        if (!_dragging)
        {
            if (Math.Abs(pos.Y - _pressedAt.Y) < 5 || !vm.IsList) return;
            _dragging = true;
            _dragItem.IsDragging = true;
        }
        var target = TargetIndex(e.GetPosition(ListItems));
        if (target >= 0) vm.MoveTo(_dragItem, target);
        e.Handled = true;
    }

    /// <summary>Index of the list row under the pointer (rows above → 0, below → last).</summary>
    internal int TargetIndex(Point inList)
    {
        var count = ListItems.ItemCount;
        if (count == 0) return -1;
        for (int i = 0; i < count; i++)
        {
            if (ListItems.ContainerFromIndex(i) is not Control c) continue;
            var b = c.Bounds;
            if (inList.Y < b.Bottom) return i;
        }
        return count - 1;
    }

    private void OnRankReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragItem is null) return;
        var handle = _handle;
        var wasDrag = _dragging;
        e.Pointer.Capture(null);
        EndDrag();
        e.Handled = true;
        if (!wasDrag && handle is not null) FlyoutBase.ShowAttachedFlyout(handle);
    }

    private void EndDrag()
    {
        if (_dragItem is not null) _dragItem.IsDragging = false;
        _dragItem = null;
        _handle = null;
        _dragging = false;
    }
}
