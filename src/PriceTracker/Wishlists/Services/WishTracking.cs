using System.Text.RegularExpressions;
using PriceTracker.Models;
using PriceTracker.Wishlists.Models;

namespace PriceTracker.Wishlists.Services;

/// <summary>Bridges wishlist products and Price Tracker's price history / deal rules.</summary>
public static partial class WishTracking
{
    /// <summary>
    /// A view of a wishlist product as a Price Tracker item. The history lists are shared, not copied.
    /// The live Geizhals price is used (not the user's corrections): deals compare against Geizhals' own history.
    /// </summary>
    public static ItemEntry AsItem(WishEntry e) => new()
    {
        Url = e.ProductUrl ?? "",
        Name = e.Name,
        ImageUrl = e.ImageUrl,
        Added = e.Added,
        NewPrice = e.Price?.Price,
        NewShop = e.Price?.Shop,
        OfferCount = e.Price?.OfferCount ?? 0,
        UsedPrice = e.UsedPrice,
        UsedLabel = e.UsedLabel,
        UsedUrl = e.UsedUrl,
        LastChecked = e.LastChecked,
        LastError = e.LastError,
        History = e.History,
        GeizhalsHistory = e.GeizhalsHistory,
        GeizhalsHistoryFetched = e.GeizhalsHistoryFetched,
    };

    /// <summary>A tracked Price Tracker item turned into a wishlist product (history and used offer kept).</summary>
    public static WishEntry FromItem(ItemEntry i)
    {
        var id = GeizhalsIdOf(i.Url);
        return new WishEntry
        {
            Kind = EntryKind.Product,
            Name = i.Name,
            GeizhalsId = id,
            ProductUrl = i.Url,
            ImageUrl = i.ImageUrl,
            Added = i.Added,
            Price = i.NewPrice is { } p
                ? new PriceSnapshot { Price = p, Shop = i.NewShop ?? "", ShopUrl = i.Url.Split('#')[0] + "#offerlist", OfferCount = i.OfferCount, Updated = i.LastChecked ?? i.Added }
                : null,
            LowestSeen = i.NewPrice,
            UsedPrice = i.UsedPrice,
            UsedLabel = i.UsedLabel,
            UsedUrl = i.UsedUrl,
            History = i.History,
            GeizhalsHistory = i.GeizhalsHistory,
            GeizhalsHistoryFetched = i.GeizhalsHistoryFetched,
            LastChecked = i.LastChecked,
            LastError = i.LastError,
        };
    }

    /// <summary>"…-a3282190.html" → "3282190".</summary>
    public static string? GeizhalsIdOf(string? url) =>
        url is not null && ProductIdRegex().Match(url) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>"…-v12345.html" → "12345" (a Geizhals variant page: all versions of a product).</summary>
    public static string? VariantIdOf(string? url) =>
        url is not null && VariantIdRegex().Match(url) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"-a(\d+)\.html")] private static partial Regex ProductIdRegex();
    [GeneratedRegex(@"-v(\d+)\.html")] private static partial Regex VariantIdRegex();
}
