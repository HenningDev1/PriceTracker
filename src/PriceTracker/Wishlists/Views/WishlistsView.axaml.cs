using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using PriceTracker.Wishlists.ViewModels;

namespace PriceTracker.Wishlists.Views;

/// <summary>The Wishlist page: the lists on the left, the open list, and the price history pane.</summary>
public partial class WishlistsView : UserControl
{
    public WishlistsView()
    {
        InitializeComponent();
        ShareCard.Host = Root;
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not WishlistsViewModel vm) return;
        vm.PickSaveFile = PickSaveFileAsync;
        vm.PickOpenFile = PickOpenFileAsync;
        vm.FocusSearch = () => this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "SearchBox")?.Focus();
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ShareCard.Host = Root;
        // Keyboard shortcuts need the focus inside the page
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!IsKeyboardFocusWithin) Focus(); });
    }

    private void OnOverlayPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is WishlistsViewModel { Overlay: DecorateViewModel or ExportViewModel } vm) vm.CloseOverlay();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not WishlistsViewModel vm) return;
        if (e.Key == Key.Escape && vm.Overlay is not null)
        {
            vm.CloseOverlay();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && vm.Details is not null)
        {
            vm.Details = null;
            e.Handled = true;
        }
        else if (vm.Overlay is null && e.KeyModifiers == KeyModifiers.Control)
        {
            switch (e.Key)
            {
                case Key.F: vm.FocusSearch?.Invoke(); e.Handled = true; break;
                case Key.R: _ = vm.RefreshAllAsync(); e.Handled = true; break;
                case Key.N: vm.NewListCommand.Execute(null); e.Handled = true; break;
                case Key.E: vm.ExportCommand.Execute(null); e.Handled = true; break;
            }
        }
        else if (e.Key == Key.F5 && vm.Overlay is null)
        {
            _ = vm.RefreshAllAsync();
            e.Handled = true;
        }
    }

    private async Task<string?> PickSaveFileAsync(string title, string name, string extension)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return null;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = name + "." + extension,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(extension.ToUpperInvariant() + " file") { Patterns = ["*." + extension] }],
        });
        return file?.TryGetLocalPath();
    }

    private async Task<string?> PickOpenFileAsync(string title)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return null;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Wishlist file") { Patterns = ["*.json"] }],
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }
}
