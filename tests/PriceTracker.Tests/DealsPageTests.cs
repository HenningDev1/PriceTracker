using Avalonia.Headless.XUnit;
using PriceTracker.Models;
using PriceTracker.Services;
using PriceTracker.ViewModels;
using PriceTracker.Wishlists.Services;
using Xunit;

namespace PriceTracker.Tests;

public sealed class DealsPageTests
{
    private static DealsPageViewModel Deals(params GameEntry[] games)
    {
        WishlistStore.Book.Lists.Clear();
        var tracker = new Tracker(new AppData { Games = [.. games] }, new AppSettings()) { AutoRefreshEnabled = false };
        var page = new DealsPageViewModel(tracker);
        page.Reload();
        return page;
    }

    [AvaloniaFact]
    public void A_steam_sale_still_offers_the_cheaper_key_first()
    {
        var page = Deals(new GameEntry
        {
            AppId = 632470, Name = "Disco Elysium", SteamPrice = 9.49m, SteamRegular = 37.99m, Discount = 75,
            KeyPrice = 3.06m, KeySource = "GG.deals", GgDealsUrl = "https://gg.deals/game/disco-elysium/",
        });
        var deal = Assert.Single(page.Deals);
        Assert.Equal("3,06 €", deal.PriceText);
        Assert.Equal("with a key", deal.PriceSource);
        Assert.Equal(["View keys", "Steam", "SteamDB"], deal.Links.Select(l => l.Label));
        Assert.Equal("https://gg.deals/game/disco-elysium/", deal.MainLink!.Url);
        Assert.True(deal.BCheaper);
        Assert.False(deal.ACheaper);
        Assert.Equal("9,49 €  −75%", deal.APrice);
        Assert.NotNull(deal.ShowDetails);
    }

    [AvaloniaFact]
    public void Steam_comes_first_when_it_is_cheaper_or_there_is_no_key()
    {
        var page = Deals(
            new GameEntry { AppId = 1, Name = "Cheap on Steam", SteamPrice = 0.97m, SteamRegular = 9.75m, Discount = 90, KeyPrice = 1.20m, KeyPageUrl = "https://www.keyforsteam.de/x/" },
            new GameEntry { AppId = 2, Name = "No key", SteamPrice = 3m, SteamRegular = 12m, Discount = 75 });

        var steam = page.Deals.Single(d => d.Name == "Cheap on Steam");
        Assert.Equal(["Steam", "View keys", "SteamDB"], steam.Links.Select(l => l.Label));
        Assert.Equal("on Steam", steam.PriceSource);

        var noKey = page.Deals.Single(d => d.Name == "No key");
        Assert.Equal(["Steam", "SteamDB"], noKey.Links.Select(l => l.Label));
        Assert.False(noKey.HasCompare);
        Assert.False(noKey.HasPriceSource);
    }

    [AvaloniaFact]
    public void Clicking_a_deal_opens_the_game_or_item_with_its_details()
    {
        WishlistStore.Book.Lists.Clear();
        var product = new PriceTracker.Wishlists.Models.WishEntry { Kind = PriceTracker.Wishlists.Models.EntryKind.Product, Name = "Mouse", GeizhalsId = "1" };
        var folder = new PriceTracker.Wishlists.Models.WishEntry { Kind = PriceTracker.Wishlists.Models.EntryKind.Folder, Name = "Mice", IsExpanded = false, Children = [product] };
        WishlistStore.Book.Lists.Add(new PriceTracker.Wishlists.Models.Wishlist { Name = "A" });
        WishlistStore.Book.Lists.Add(new PriceTracker.Wishlists.Models.Wishlist { Name = "B", Entries = [folder] });
        var data = new AppData { Games = [new GameEntry { AppId = 1, Name = "One" }, new GameEntry { AppId = 2, Name = "Two" }] };
        var tracker = new Tracker(data, new AppSettings()) { AutoRefreshEnabled = false };
        var hub = new PriceTracker.Wishlists.ViewModels.WishlistsViewModel();
        var main = new MainViewModel(tracker, hub);

        main.Games.Filter = "One";
        main.ShowGame(2);
        Assert.Same(main.Games, main.Current);
        Assert.Equal(2, main.Games.Selected!.AppId);

        main.ShowWishlistItem(product);
        Assert.Same(main.Wishlists, main.Current);
        Assert.Equal("B", hub.CurrentList!.Name);
        Assert.Same(product, hub.Details!.Entry.Model);
        Assert.True(hub.CurrentList.Entries[0].IsExpanded);
    }
}
