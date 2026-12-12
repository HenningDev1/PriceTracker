using Avalonia.Headless.XUnit;
using PriceTracker.Models;
using PriceTracker.Services;
using PriceTracker.Wishlists.Models;
using PriceTracker.Wishlists.Services;
using PriceTracker.Wishlists.ViewModels;
using Xunit;

namespace PriceTracker.Tests;

/// The parts that came from joining Wishlist and Price Tracker: used offers, history, deals and the data move.
public sealed class MergeTests
{
    private static string Item(string name, string label, string price, string url) => $"""
        <li class="toplist__listitem">
        <div class="toplist__image"><a href="{url}" class="toplist__link"><img alt="{name}"></a></div>
        <div class="toplist__text">
        <a
        href="{url}"
        rel="nofollow noopener"
        class="toplist__link"
        onclick="window._gh.track('Refurbished products', 'Click', '{name}');"
        >
        {name}
        <br>
        <span class="toplist__link--secondary">
        <span class=notrans>{label}</span>
        </span>
        </a>
        </div>
        <div class="toplist__text toplist__text--price">
        <a href="{url}" class="toplist__link toplist__link--secondary link-secondary">
        ab <b><span class="gh_price">€ {price}</span></b>
        <br><div class="toplist__percent">-33%</div></a>
        </div>
        </li>
        """;

    private static readonly string RefurbishedPage =
        "<style>.toplist--refurbished{margin-top:4px}</style>" +
        "<li class=\"toplist__listitem\">not a used offer</li>" +
        "<div class=\"toplist toplist--refurbished toplist--tabs\"><ul>" +
        Item("Apple iPhone 15 128GB schwarz", "Wie neu, mit Garantie", "448,00", "https://geizhals.de/redir/AAA") +
        Item("Apple iPhone 14 128GB schwarz", "Sehr gut", "301,00", "https://geizhals.de/redir/OLD") +
        Item("Apple iPhone 15 128GB schwarz", "Gut", "429,90", "https://geizhals.de/redir/BBB") +
        "</ul></div>";

    [Fact]
    public void Used_offer_is_the_cheapest_refurbished_offer_of_the_same_product()
    {
        var used = GeizhalsClient.ParseUsed(RefurbishedPage, "Apple iPhone 15 128GB schwarz");
        Assert.NotNull(used);
        Assert.Equal(429.90m, used.Price);   // the older iPhone 14 is cheaper but a different product
        Assert.Equal("Gut", used.Label);
        Assert.Equal("https://geizhals.de/redir/BBB", used.Url);

        Assert.Null(GeizhalsClient.ParseUsed(RefurbishedPage, "Samsung Galaxy S25"));
        Assert.Null(GeizhalsClient.ParseUsed("<html>no box</html>", "Apple iPhone 15 128GB schwarz"));
    }

    [Fact]
    public void History_records_changes_but_not_the_same_price_twice_a_day()
    {
        var history = new List<PricePoint>();
        Tracker.Record(history, 100m, 70m);
        Tracker.Record(history, 100m, 70m);
        Assert.Single(history);
        Tracker.Record(history, 95m, 70m);
        Assert.Equal(2, history.Count);
        Tracker.Record(history, null, null);
        Assert.Equal(2, history.Count);
    }

    private static WishEntry Tracked(string name, decimal now, decimal usual, decimal? used = null)
    {
        var e = new WishEntry
        {
            Kind = EntryKind.Product,
            Name = name,
            GeizhalsId = "123",
            ProductUrl = "https://geizhals.de/x-a123.html",
            Price = new PriceSnapshot { Price = now, Shipping = 0, Shop = "Shop", ShopUrl = "https://geizhals.de/redir/x" },
            UsedPrice = used,
            UsedLabel = used is null ? null : "Refurbished",
        };
        for (int d = 30; d >= 1; d--) e.History.Add(new PricePoint { Time = DateTime.Now.AddDays(-d), A = usual });
        e.History.Add(new PricePoint { Time = DateTime.Now, A = now });
        return e;
    }

    [Fact]
    public void Wishlist_products_get_price_tracker_deals()
    {
        var s = new AppSettings();
        var cheap = WishTracking.AsItem(Tracked("Mouse", 70m, 100m));
        var deals = DealRules.ForItem(cheap, s);
        Assert.Contains(deals, d => d.Kind == DealKind.AllTimeLow);
        Assert.Equal(100m, DealRules.UsualPrice(cheap));

        Assert.Empty(DealRules.ForItem(WishTracking.AsItem(Tracked("Mouse", 100m, 100m)), s));

        var used = DealRules.ForItem(WishTracking.AsItem(Tracked("Phone", 100m, 100m, used: 50m)), s);
        Assert.Contains(used, d => d.Kind == DealKind.UsedBargain);
    }

    [Fact]
    public void Item_round_trips_with_history_and_used_offer()
    {
        var item = new ItemEntry
        {
            Url = "https://geizhals.de/logitech-mx-master-3s-a2814827.html",
            Name = "MX Master 3S",
            NewPrice = 79m, NewShop = "Shop", OfferCount = 40,
            UsedPrice = 55m, UsedLabel = "Sehr gut", UsedUrl = "https://geizhals.de/redir/u",
            History = [new PricePoint { Time = DateTime.Now, A = 79m, B = 55m }],
        };
        var e = WishTracking.FromItem(item);
        Assert.Equal("2814827", e.GeizhalsId);
        Assert.Equal(79m, e.Price!.Price);
        Assert.Equal(55m, e.UsedPrice);
        Assert.Same(item.History, e.History);

        var back = WishTracking.AsItem(e);
        Assert.Equal(item.Url, back.Url);
        Assert.Equal(79m, back.NewPrice);
        Assert.Equal("Sehr gut", back.UsedLabel);
        Assert.Same(e.History, back.History);
    }

    [AvaloniaFact]
    public void Refreshing_a_wishlist_product_records_history_and_the_used_offer()
    {
        WishlistStore.Book.Lists.Clear();
        WishlistStore.Book.Lists.Add(new Wishlist
        {
            Name = "T",
            Entries = [new WishEntry { Kind = EntryKind.Product, Name = "Phone", GeizhalsId = "1", ProductUrl = "https://geizhals.de/x-a1.html" }],
        });
        var entry = new WishlistsViewModel().Lists.Single().Entries.Single();
        entry.Apply(new ProductInfo("1", "Phone", "https://geizhals.de/x-a1.html", null,
            [new Offer(600m, 0m, "Shop", "https://geizhals.de/redir/x", "", true)])
        { Used = new UsedOffer(380m, "Wie neu", "https://geizhals.de/redir/u") });

        var m = entry.Model;
        Assert.Equal(380m, m.UsedPrice);
        Assert.Equal("Wie neu", m.UsedLabel);
        Assert.NotNull(m.LastChecked);
        var point = Assert.Single(m.History);
        Assert.Equal(600m, point.A);
        Assert.Equal(380m, point.B);
        Assert.True(entry.HasUsed);
        Assert.True(entry.IsDeal); // 37 % under new
    }

    [Fact]
    public void Migration_moves_tracked_items_and_imports_the_wishlist_app_once()
    {
        var appFolder = Path.Combine(Path.GetTempPath(), "WishlistAppTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(appFolder);
        var old = new WishlistBook { Lists = [new Wishlist { Name = "Birthday", Entries = [new WishEntry { Kind = EntryKind.Product, Name = "Book" }] }] };
        WishStorage.Save(Path.Combine(appFolder, "wishlists.json"), old);
        File.WriteAllText(Path.Combine(appFolder, "settings.json"), """{ "CheapestIncludesShipping": false, "ShopCountries": ["de","at"] }""");

        try
        {
            var data = new AppData
            {
                Items =
                [
                    new ItemEntry { Url = "https://geizhals.de/a-a1.html", Name = "Asus RTX 5070", Folder = "RTX 5070", Added = DateTime.Now.AddDays(-3) },
                    new ItemEntry { Url = "https://geizhals.de/b-a2.html", Name = "MSI RTX 5070", Folder = "RTX 5070", Added = DateTime.Now.AddDays(-2) },
                    new ItemEntry { Url = "https://geizhals.de/rtx-5070-v77.html", Name = "RTX 5070", Folder = "RTX 5070", Added = DateTime.Now.AddDays(-2),
                                    History = [new PricePoint { Time = DateTime.Now.AddDays(-2), A = 599m }] },
                    new ItemEntry { Url = "https://geizhals.de/m-a3.html", Name = "Mouse", NewPrice = 49m, Added = DateTime.Now.AddDays(-1) },
                    new ItemEntry { Url = "https://geizhals.de/?cat=gra16_512&v=e&fs=x-v9.html", Name = "Any RTX 5080", Added = DateTime.Now },
                ],
            };
            var settings = new AppSettings();
            var book = new WishlistBook();

            var result = WishlistMigration.Run(data, settings, book, appFolder);
            Assert.Equal(new WishlistMigration.Result(5, 1), result);
            Assert.Empty(data.Items);
            Assert.True(settings.WishlistsMigrated);

            var tracked = book.Lists[0];
            Assert.Equal("Tracked items", tracked.Name);
            Assert.Equal(tracked.Id, settings.LastListId);
            Assert.Equal(["Any RTX 5080", "Mouse", "RTX 5070"], tracked.Entries.Select(e => e.Name));
            var folder = tracked.Entries.Single(e => e.Name == "RTX 5070");
            Assert.True(folder.IsFolder);
            Assert.Equal(["Asus RTX 5070", "MSI RTX 5070"], folder.Children.Select(e => e.Name));
            Assert.Equal("77", folder.VariantId);              // the "all versions" link is kept on the folder
            Assert.Equal(599m, Assert.Single(folder.History).A);
            var any = tracked.Entries.Single(e => e.Name == "Any RTX 5080");
            Assert.True(any.IsFolder);
            Assert.Equal("9", any.VariantId);
            Assert.Equal(49m, tracked.Entries.Single(e => e.Name == "Mouse").Price!.Price);
            Assert.Contains(book.Lists, l => l.Name == "Birthday");

            // Runs only once
            Assert.Equal(new WishlistMigration.Result(0, 0), WishlistMigration.Run(new AppData { Items = [new ItemEntry { Name = "x" }] }, settings, book, appFolder));
            Assert.Equal(2, book.Lists.Count);
        }
        finally { Directory.Delete(appFolder, true); }
    }

    [Fact]
    public void Migration_is_not_repeated_when_an_old_version_drops_the_settings_flag()
    {
        var book = new WishlistBook();
        var data = new AppData { Items = [new ItemEntry { Url = "https://geizhals.de/m-a3.html", Name = "Mouse" }] };
        WishlistMigration.Run(data, new AppSettings(), book, Path.Combine(Path.GetTempPath(), "none-" + Guid.NewGuid()));
        Assert.True(book.Migrated);
        Assert.Single(book.Lists);

        // Price Tracker 1.x saved settings.json without WishlistsMigrated and data.json with its items again
        var oldSettings = new AppSettings();
        var again = WishlistMigration.Run(new AppData { Items = [new ItemEntry { Name = "Mouse" }] }, oldSettings, book);
        Assert.Equal(new WishlistMigration.Result(0, 0), again);
        Assert.Single(book.Lists);
        Assert.True(oldSettings.WishlistsMigrated);
    }

    [Fact]
    public void Versions_compare_without_the_commit_hash()
    {
        Assert.Equal(new Version(1, 0, 0), SingleInstance.VersionOf("1.0.0+58fd56dc"));
        Assert.True(SingleInstance.VersionOf("1.0.0+58fd56dc") < SingleInstance.VersionOf("2.0.0.0"));
        Assert.Null(SingleInstance.VersionOf(null));
    }
}
