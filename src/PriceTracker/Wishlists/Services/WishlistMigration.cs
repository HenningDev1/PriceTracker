using System.Text.Json;
using System.Text.Json.Nodes;
using PriceTracker.Models;
using PriceTracker.Wishlists.Models;

namespace PriceTracker.Wishlists.Services;

/// <summary>
/// Brings the old data into the wishlists, once:
/// • the items Price Tracker tracked before (with their folders, price history and used offers) become a wishlist;
/// • the lists of the separate Wishlist app (%APPDATA%\Wishlist, or its older name Wishly) are imported,
///   together with its price settings.
/// Nothing is deleted: data.json keeps a backup copy, the Wishlist app's folder stays as it is.
/// </summary>
public static class WishlistMigration
{
    public sealed record Result(int TrackedItems, int ImportedLists);

    public static Result Run(AppData data, AppSettings settings, WishlistBook book, string? wishlistAppFolder = null)
    {
        if (settings.WishlistsMigrated || book.Migrated)
        {
            settings.WishlistsMigrated = book.Migrated = true;
            return new Result(0, 0);
        }
        bool bookWasEmpty = book.Lists.Count == 0;

        // 1. The Wishlist app's lists
        int imported = 0;
        foreach (var folder in wishlistAppFolder is null ? WishlistAppFolders() : [wishlistAppFolder])
        {
            var file = Path.Combine(folder, "wishlists.json");
            if (!File.Exists(file)) continue;
            var old = WishStorage.Load<WishlistBook>(file);
            var known = book.Lists.Select(l => l.Id).ToHashSet();
            foreach (var l in old.Lists.Where(l => known.Add(l.Id)))
            {
                book.Lists.Add(l);
                imported++;
            }
            ImportSettings(Path.Combine(folder, "settings.json"), settings, importLastList: bookWasEmpty);
            break; // the newest folder wins; "Wishly" is only read when "Wishlist" doesn't exist
        }

        // 2. Price Tracker's tracked items
        int items = data.Items.Count;
        if (items > 0)
        {
            var list = new Wishlist
            {
                Name = "Tracked items",
                Description = "Moved here from Price Tracker's item list",
                Decor = new WishlistDecor { Cover = "Lagoon", Icon = "Chip", ShowShipping = true },
            };
            var folders = new Dictionary<string, WishEntry>();
            foreach (var i in data.Items.OrderBy(i => i.Added))
            {
                // A "-v" link tracked the cheapest of all versions: it becomes a folder that is filled with
                // those versions on the next start, and keeps the price history recorded so far.
                var variantId = WishTracking.GeizhalsIdOf(i.Url) is null ? WishTracking.VariantIdOf(i.Url) : null;
                if (i.Folder is { Length: > 0 } name)
                {
                    if (!folders.TryGetValue(name, out var f))
                    {
                        f = new WishEntry { Kind = EntryKind.Folder, Name = name, Added = i.Added };
                        folders[name] = f;
                        list.Entries.Add(f);
                    }
                    if (variantId is null) f.Children.Add(WishTracking.FromItem(i));
                    else
                    {
                        // The folder already groups the versions; it takes over the "all versions" link
                        f.VariantId = variantId;
                        f.History = i.History;
                        f.ImageUrl ??= i.ImageUrl;
                    }
                }
                else list.Entries.Add(variantId is null
                    ? WishTracking.FromItem(i)
                    : new WishEntry { Kind = EntryKind.Folder, Name = i.Name, VariantId = variantId, ImageUrl = i.ImageUrl, Added = i.Added, History = i.History });
            }
            // Newest first, like a wishlist shows new things at the top
            list.Entries.Reverse();
            book.Lists.Insert(0, list);
            if (bookWasEmpty || imported == 0) settings.LastListId = list.Id;
            BackupData();
            data.Items.Clear();
        }

        settings.WishlistsMigrated = book.Migrated = true;
        return new Result(items, imported);
    }

    /// <summary>%APPDATA%\Wishlist, else %APPDATA%\Wishly (the app's first name).</summary>
    public static IEnumerable<string> WishlistAppFolders()
    {
        // Screenshots, demos and tests run on their own data folder: never read the real lists there
        if (Environment.GetEnvironmentVariable("PRICETRACKER_DATA_DIR") is { Length: > 0 }) yield break;
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        foreach (var name in new[] { "Wishlist", "Wishly" })
        {
            var dir = Path.Combine(appData, name);
            if (Directory.Exists(dir) && !string.Equals(Path.GetFullPath(dir), Path.GetFullPath(WishStorage.Folder), StringComparison.OrdinalIgnoreCase))
                yield return dir;
        }
    }

    /// <summary>Takes over the Wishlist app's price settings (appearance stays Price Tracker's).</summary>
    private static void ImportSettings(string file, AppSettings s, bool importLastList)
    {
        try
        {
            if (!File.Exists(file)) return;
            if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject o) return;
            if (o["ShopCountries"] is JsonArray shops)
                s.ShopCountries = shops.Select(n => n?.GetValue<string>()).OfType<string>().Where(c => c.Length == 2).ToList();
            if (o["CheapestIncludesShipping"]?.GetValue<bool>() is { } ship) s.CheapestIncludesShipping = ship;
            if (o["RefreshOnStartup"]?.GetValue<bool>() is { } refresh) s.RefreshOnStartup = refresh;
            if (o["Region"]?.GetValue<string>() is "de" or "at" or "eu" && s.GeizhalsDomain == "geizhals.de")
                s.GeizhalsDomain = "geizhals." + o["Region"]!.GetValue<string>();
            if (importLastList && o["LastListId"]?.GetValue<string>() is { } last) s.LastListId = last;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IOException) { /* keep defaults */ }
    }

    private static void BackupData()
    {
        try
        {
            var file = Path.Combine(PriceTracker.Services.Storage.DataDir, "data.json");
            var backup = Path.Combine(PriceTracker.Services.Storage.DataDir, "data.before-wishlists.json");
            if (File.Exists(file) && !File.Exists(backup)) File.Copy(file, backup);
        }
        catch { /* best effort */ }
    }
}
