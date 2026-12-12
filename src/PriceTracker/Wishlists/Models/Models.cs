using System.Text.Json.Serialization;
using PriceTracker.Models;

namespace PriceTracker.Wishlists.Models;

public enum EntryKind { Product, Folder }

/// <summary>A product or a folder of products in a wishlist.</summary>
public sealed class WishEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public EntryKind Kind { get; set; }
    public string Name { get; set; } = "";
    /// <summary>True once the user renamed the item; price refreshes then leave the name alone.</summary>
    public bool CustomName { get; set; }
    public string Note { get; set; } = "";
    /// <summary>0 = none, 1–3 = how much it's wanted.</summary>
    public int Priority { get; set; }
    public DateTime Added { get; set; } = DateTime.Now;

    // ---- Product
    /// <summary>Geizhals product id (the number in "...-a3282190.html").</summary>
    public string? GeizhalsId { get; set; }
    /// <summary>Canonical Geizhals product page.</summary>
    public string? ProductUrl { get; set; }
    public string? ImageUrl { get; set; }
    public PriceSnapshot? Price { get; set; }
    /// <summary>Lowest total ever seen (for the "price dropped" badge).</summary>
    public decimal? LowestSeen { get; set; }

    // ---- Price tracking (from Price Tracker): history, used offers, last check
    /// <summary>Cheapest used / refurbished offer listed on the Geizhals page.</summary>
    public decimal? UsedPrice { get; set; }
    public string? UsedLabel { get; set; }
    public string? UsedUrl { get; set; }
    /// <summary>Prices recorded at each refresh: A = cheapest new price, B = cheapest used price.</summary>
    public List<PricePoint> History { get; set; } = [];
    /// <summary>Geizhals' own daily best-price history (only the days the price changed), A = new price.</summary>
    public List<PricePoint> GeizhalsHistory { get; set; } = [];
    public DateTime? GeizhalsHistoryFetched { get; set; }
    public DateTime? LastChecked { get; set; }
    public string? LastError { get; set; }

    // ---- The user's own corrections; they survive price refreshes
    /// <summary>Price set by hand; replaces the live price.</summary>
    public decimal? ManualPrice { get; set; }
    /// <summary>Shipping set by hand (0 = free); replaces the live shipping cost.</summary>
    public decimal? ManualShipping { get; set; }
    /// <summary>Percentage added to the live price, e.g. 19 for VAT on a net price.</summary>
    public decimal? ExtraPercent { get; set; }

    [JsonIgnore] public bool HasAdjustments => ManualPrice is not null || ManualShipping is not null || ExtraPercent is > 0;

    // ---- Folder
    public bool IsExpanded { get; set; }
    /// <summary>Geizhals variant page (all versions of a product) whose versions still have to be loaded into this folder.</summary>
    public string? VariantId { get; set; }
    public List<WishEntry> Children { get; set; } = [];

    [JsonIgnore] public bool IsFolder => Kind == EntryKind.Folder;
    /// <summary>A product added from a link to another shop: price and picture come from that page.</summary>
    [JsonIgnore] public bool IsShopLink => Kind == EntryKind.Product && GeizhalsId is null && ProductUrl is { Length: > 0 };
}

/// <summary>Cheapest offer at the time of the last refresh.</summary>
public sealed class PriceSnapshot
{
    public decimal Price { get; set; }
    /// <summary>Shipping cost; 0 = free shipping, null = unknown.</summary>
    public decimal? Shipping { get; set; }
    public string Shop { get; set; } = "";
    /// <summary>Geizhals redirect link to the shop's offer.</summary>
    public string ShopUrl { get; set; } = "";
    public string Availability { get; set; } = "";
    public int OfferCount { get; set; }
    public DateTime Updated { get; set; }

    [JsonIgnore] public decimal Total => Price + (Shipping ?? 0);
}

public sealed class WishlistDecor
{
    public string Icon { get; set; } = "Gift";
    public string Cover { get; set; } = "Sunset";
    public string Pattern { get; set; } = "Dots";
    /// <summary>List or Grid.</summary>
    public string Layout { get; set; } = "List";
    /// <summary>Default, Serif, Rounded, Mono or Handwritten.</summary>
    public string TitleStyle { get; set; } = "Default";
    public bool ShowImages { get; set; } = true;
    public bool ShowShipping { get; set; } = true;
    public bool ShowNotes { get; set; } = true;
    /// <summary>Tints item cards with the cover colour.</summary>
    public bool TintedCards { get; set; }
    /// <summary>Optional ranking: items are numbered #1, #2 … in list order and can be dragged into place.</summary>
    public bool Ranked { get; set; }
}

public sealed class Wishlist
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "My Wishlist";
    public string Description { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.Now;
    public WishlistDecor Decor { get; set; } = new();
    public List<WishEntry> Entries { get; set; } = [];
}

public sealed class WishlistBook
{
    public int Version { get; set; } = 1;
    /// <summary>Price Tracker's one-time move of old data is done (kept here too: Price Tracker 1.x rewrites settings.json without it).</summary>
    public bool Migrated { get; set; }
    public List<Wishlist> Lists { get; set; } = [];
}
