using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PriceTracker.Wishlists.Views;

public partial class EditPriceSheet : UserControl
{
    public EditPriceSheet() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        PriceBox.Focus();
        PriceBox.SelectAll();
    }
}
