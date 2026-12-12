using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using PriceTracker.Services;
using PriceTracker.ViewModels;
using PriceTracker.Views;
using PriceTracker.Wishlists.Services;
using PriceTracker.Wishlists.ViewModels;

namespace PriceTracker;

public partial class App : Application
{
    public static MainViewModel? Main { get; private set; }
    public static Tracker? Tracker { get; private set; }
    public static WishlistsViewModel? Wishlists { get; private set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var screenshot = Environment.GetEnvironmentVariable("PRICETRACKER_SCREENSHOT");
            bool automated = screenshot != null || Environment.GetEnvironmentVariable("PRICETRACKER_SELFTEST") != null;
            if (Environment.GetEnvironmentVariable("PRICETRACKER_DEMO") == "1") DemoData.Write();

            var settings = Storage.LoadSettings();
            var data = Storage.LoadData();
            ThemeService.Apply(settings);

            // Wishlists: load, and bring over the old item list / the Wishlist app's lists once
            WishlistStore.Load(ensureOne: false);
            var migration = WishlistMigration.Run(data, settings, WishlistStore.Book);
            WishlistStore.EnsureOne();
            if (migration.TrackedItems > 0 || migration.ImportedLists > 0 || !File.Exists(WishlistStore.FilePath))
            {
                WishlistStore.SaveNow();
                Storage.SaveData(data);
                Storage.SaveSettings(settings);
            }
            WireBrowser();

            Tracker = new Tracker(data, settings) { AutoRefreshEnabled = !automated };
            Wishlists = new WishlistsViewModel();
            Tracker.Wishlists = Wishlists;
            Wishlists.PricesChanged += Tracker.NotifyChanged;

            Main = new MainViewModel(Tracker, Wishlists);
            var window = new MainWindow { DataContext = Main };
            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, _) =>
            {
                Tracker.Save();
                WishlistStore.SaveNow();
            };
            Tracker.Start();

            if (!automated)
                Dispatcher.UIThread.Post(async () =>
                {
                    await Wishlists.FillVariantFoldersAsync();
                    if (settings.RefreshOnStartup) await Wishlists.RefreshAllAsync(quiet: true);
                    if (migration.TrackedItems > 0)
                        Wishlists.Toast($"Your {migration.TrackedItems} tracked item(s) are now in the wishlist “Tracked items”");
                }, DispatcherPriority.Background);
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// Geizhals' long-term price history (and pages Geizhals refuses to plain requests) are read
    /// through the built-in browser when the WebView2 runtime is installed.
    private static void WireBrowser()
    {
        EntryViewModel.HistoryFetcher = (url, ct) => GeizhalsService.GetHistoryAsync(url, ct);
        GeizhalsClient.BrowserFallback = async (url, ct) => BrowserFetcher.IsAvailable ? await GeizhalsService.GetHtmlAsync(url, ct) : null;
        GeizhalsClient.SearchFallback = async (query, ct) =>
        {
            if (!BrowserFetcher.IsAvailable) return null;
            var hits = await GeizhalsService.SearchAsync(ThemeService.Current.GeizhalsDomain, query, ct);
            return hits.Select(h => WishTracking.GeizhalsIdOf(h.Url) is { } id
                    ? new SearchHit(SearchHitKind.Product, id, h.Name, h.Image)
                    : WishTracking.VariantIdOf(h.Url) is { } vid ? new SearchHit(SearchHitKind.Variant, vid, h.Name, h.Image) : null)
                .OfType<SearchHit>().ToList();
        };
    }
}
