using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PriceTracker.Wishlists.Services;
using PriceTracker.Wishlists.ViewModels;

namespace PriceTracker.Wishlists.Views;

/// <summary>The decorated list as one tall picture, used for the PNG export.</summary>
public partial class ShareCard : UserControl
{
    public ShareCard() => InitializeComponent();

    /// <summary>Panel inside the main window the card is laid out in (it needs the app's styles).</summary>
    public static Panel? Host { get; set; }

    public static async Task SaveAsync(WishlistViewModel list, string path)
    {
        // Make sure every picture is in memory before rendering
        foreach (var e in list.AllProducts.Where(p => p.Image is null && p.Model.ImageUrl is not null))
            e.Image = await ImageCache.GetAsync(e.Model.ImageUrl);

        var card = new ShareCard { DataContext = list };
        card.Footer.Text = $"Prices from geizhals.{GeizhalsClient.Region} · {DateTime.Now:dd.MM.yyyy} · made with Price Tracker";
        var host = Host ?? (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow?.Content as Panel
            ?? throw new InvalidOperationException("No window to render in.");

        // Lay it out off-screen inside the window so styles and resources apply.
        // Scaling with a LayoutTransform (not the bitmap DPI) keeps every part at the same scale.
        const double scale = 2; // crisp on high-DPI screens and when zoomed in
        var scaler = new LayoutTransformControl { LayoutTransform = new ScaleTransform(scale, scale), Child = card };
        var canvas = new Canvas { IsHitTestVisible = false };
        Canvas.SetLeft(scaler, -30000);
        canvas.Children.Add(scaler);
        host.Children.Add(canvas);
        try
        {
            for (int i = 0; i < 4; i++)
            {
                await Task.Delay(40);
                scaler.UpdateLayout();
            }
            var size = new PixelSize((int)Math.Ceiling(scaler.Bounds.Width), (int)Math.Ceiling(scaler.Bounds.Height));
            using var bitmap = new RenderTargetBitmap(size);
            bitmap.Render(scaler);
            bitmap.Save(path);
        }
        finally
        {
            host.Children.Remove(canvas);
        }
    }
}
