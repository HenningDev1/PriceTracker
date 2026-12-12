using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PriceTracker.Wishlists.Views;

public partial class PromptSheet : UserControl
{
    public PromptSheet() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Input.Focus();
        Input.SelectAll();
    }
}
