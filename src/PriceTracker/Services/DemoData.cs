using PriceTracker.Models;
using PriceTracker.Wishlists.Models;
using PriceTracker.Wishlists.Services;

namespace PriceTracker.Services;

/// Sample data used only by scripts/screenshots.ps1 (PRICETRACKER_DEMO=1 with a temporary data folder).
/// Prices are illustrative, not real quotes.
public static class DemoData
{
    public static void Write()
    {
        var rnd = new Random(7);
        var data = new AppData { LastRefresh = DateTime.Now.AddMinutes(-12) };

        GameEntry Game(int id, string name, decimal regular, int discount, decimal? key, string shop, int offers, decimal atl, bool wishlist = true, bool keyLow = false)
        {
            var price = Math.Round(regular * (100 - discount) / 100m, 2);
            var g = new GameEntry
            {
                AppId = id, Name = name, FromWishlist = wishlist,
                CoverUrl = $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{id}/header.jpg",
                SteamPrice = price, SteamRegular = regular, Discount = discount,
                KeyPrice = key, KeyShop = shop, KeyOffers = offers,
                KeyPageUrl = $"https://www.keyforsteam.de/{KeyForSteamService.Slugify(name)}-key-kaufen-preisvergleich/",
                LastChecked = DateTime.Now.AddMinutes(-12), Added = DateTime.Now.AddDays(-rnd.Next(30, 200)),
            };
            // ~5 months of history: regular price with a couple of sales, keys drifting down.
            var start = DateTime.Now.AddDays(-150);
            decimal k = (key ?? regular * 0.7m) * 1.35m;
            for (int d = 0; d <= 150; d += 3)
            {
                var t = start.AddDays(d);
                decimal steam = regular;
                if (d is >= 40 and < 54) steam = Math.Round(regular * 0.7m, 2);
                if (d is >= 100 and < 112) steam = Math.Max(atl, Math.Round(regular * 0.6m, 2));
                if (d >= 147) steam = price;
                k = Math.Max(key ?? 0, Math.Round(k - (decimal)rnd.NextDouble() * 0.9m + 0.25m, 2));
                if (d >= 147 && key.HasValue) k = key.Value;
                g.History.Add(new PricePoint { Time = t, A = steam, B = key.HasValue ? k : null });
            }
            if (!keyLow && key.HasValue)
                g.History[g.History.Count / 2].B = Math.Round(key.Value * 0.93m, 2);   // keys were cheaper once
            if (discount > 0 && price <= atl) { /* current price is the ATL */ }
            else g.SteamHistoricLow = atl;
            return g;
        }

        data.Games.AddRange(new[]
        {
            Game(1091500, "Cyberpunk 2077", 59.99m, 65, 17.85m, "Gamivo", 112, 21.00m),
            Game(1174180, "Red Dead Redemption 2", 59.99m, 75, 13.20m, "K4G", 96, 14.99m, keyLow: true),
            Game(2358720, "Black Myth: Wukong", 59.99m, 0, 27.90m, "Eneba", 74, 41.99m),
            Game(1245620, "ELDEN RING", 59.99m, 40, 27.49m, "GAMESEAL", 149, 29.99m),
            Game(1086940, "Baldur's Gate 3", 59.99m, 0, 41.50m, "Kinguin", 88, 47.99m),
            Game(1145350, "Hades II", 29.50m, 0, 24.10m, "Gamivo", 31, 29.50m),
            Game(413150, "Stardew Valley", 13.99m, 0, 9.79m, "Driffle", 54, 6.99m),
            Game(1030300, "Hollow Knight: Silksong", 19.50m, 0, 15.10m, "K4G", 40, 19.50m, wishlist: false),
        });

        ItemEntry Item(string name, string url, string img, decimal usual, decimal now, decimal? used, string? usedLabel, string shop, int offers, bool newLow = false, int days = 120)
        {
            var i = new ItemEntry
            {
                Name = name, Url = url, ImageUrl = img, NewPrice = now, NewShop = shop, OfferCount = offers,
                UsedPrice = used, UsedLabel = usedLabel, UsedUrl = used.HasValue ? url : null,
                LastChecked = DateTime.Now.AddMinutes(-12), Added = DateTime.Now.AddDays(-days),
            };
            var start = DateTime.Now.AddDays(-days);
            decimal p = usual * 1.04m, u = (used ?? 0) * 1.15m;
            for (int d = 0; d < days; d += 6)
            {
                // A calm random walk around the usual price, like real retail prices.
                if (rnd.NextDouble() < 0.55) p = Math.Round(Math.Clamp(p + usual * (decimal)(rnd.NextDouble() - 0.5) * 0.05m, usual * 0.95m, usual * 1.07m), 2);
                if (rnd.NextDouble() < 0.4) u = Math.Round(Math.Max((used ?? 0) * 1.02m, u - (used ?? 0) * (decimal)rnd.NextDouble() * 0.03m), 2);
                i.History.Add(new PricePoint { Time = start.AddDays(d), A = p, B = used.HasValue ? u : null });
            }
            if (!newLow)
            {
                // An earlier sale that was cheaper than today, so today is not an all-time low.
                var mid = i.History[i.History.Count / 2];
                mid.A = Math.Round(now * 0.94m, 2);
            }
            i.History.Add(new PricePoint { Time = DateTime.Now.AddMinutes(-12), A = now, B = used });
            return i;
        }

        data.Items.AddRange(new[]
        {
            Item("Sony WH-1000XM5 schwarz", "https://geizhals.de/sony-wh-1000xm5-schwarz-a2733874.html",
                 "https://gzhls.at/pix/d5/3a/d53a0512e3bbb23d-m.webp", 259m, 195.90m, 149.00m, "Wie neu, mit Garantie", "Alternate", 64, newLow: true),
            Item("LG UltraGear OLED 27GS95QE-B", "https://geizhals.de/lg-ultragear-oled-27gs95qe-b-a3091299.html",
                 "https://gzhls.at/pix/52/7f/527f4c79fa61875a-m.webp", 649m, 545.00m, null, null, "Cyberport", 38, newLow: true),
            Item("Apple iPhone 15 128GB blau", "https://geizhals.de/apple-iphone-15-128gb-blau-a3020646.html",
                 "https://gzhls.at/pix/8f/d6/8fd6d17ac20f45aa-n.webp", 669m, 649.00m, 389.00m, "Wie neu, mit Garantie", "kron_trade", 16),
            Item("Samsung SSD 990 PRO 2TB", "https://geizhals.de/samsung-ssd-990-pro-2tb-mz-v9p2t0bw-a2795958.html",
                 "https://gzhls.at/pix/9b/74/9b743bc70d267102-m.webp", 389m, 395.99m, null, null, "Mindfactory", 71),
            Item("Sony PlayStation 5 Pro 2TB weiß", "https://geizhals.de/sony-playstation-5-pro-2tb-weiss-a3298140.html",
                 "https://gzhls.at/pix/76/f8/76f829bcabff6ab4-m.webp", 799m, 749.00m, 619.00m, "Sehr gut, refurbished", "MediaMarkt", 27),
            Item("Zotac Gaming GeForce RTX 4070 Ti SUPER Trinity Black Edition", "https://geizhals.de/zotac-gaming-geforce-rtx-4070-ti-super-trinity-black-edition-zt-d40730d-10p-a3103639.html",
                 "https://gzhls.at/pix/d4/a0/d4a0b3f56b37749b-m.webp", 899m, 879.00m, null, null, "Caseking", 12),
            Item("GIGABYTE GeForce RTX 4070 Ti SUPER Gaming OC 16G", "https://geizhals.de/gigabyte-geforce-rtx-4070-ti-super-gaming-oc-16g-gv-n407tsgaming-oc-16gd-a3097288.html",
                 "https://gzhls.at/pix/fd/8c/fd8c834f775cb424-m.webp", 929m, 899.00m, 789.00m, "B-Ware", "Alternate", 9),
            Item("GIGABYTE GeForce RTX 4070 SUPER Windforce OC 12G", "https://geizhals.de/gigabyte-geforce-rtx-4070-super-windforce-oc-12g-gv-n407swf3oc-12gd-a3097423.html",
                 "https://gzhls.at/pix/26/c7/26c778753b5d2d3c-m.webp", 649m, 599.00m, null, null, "Mindfactory", 21, newLow: true),
        });

        foreach (var it in data.Items.Where(x => x.Name.Contains("RTX 4070"))) it.Folder = "RTX 4070 (Ti) SUPER";
        var settings = Storage.LoadSettings();
        settings.SteamProfile = "https://steamcommunity.com/id/example";

        // The tracked items become a wishlist (exactly like an update does it), then dress it up a little
        // and add a second, personal list.
        var book = new WishlistBook();
        WishlistMigration.Run(data, settings, book);
        var tech = book.Lists[0];
        tech.Name = "PC & Tech";
        tech.Description = "Upgrades I'm waiting to get cheaper";
        tech.Decor = new WishlistDecor { Cover = "Lagoon", Icon = "Chip", Pattern = "Grid", ShowShipping = true };
        var shipping = new Dictionary<string, decimal> { ["Sony WH"] = 0m, ["LG Ultra"] = 6.99m, ["Apple iPhone"] = 0m, ["Samsung SSD"] = 4.99m, ["PlayStation"] = 0m, ["Zotac"] = 9.99m, ["GIGABYTE GeForce RTX 4070 Ti"] = 7.99m, ["Windforce"] = 6.99m };
        foreach (var e in tech.Entries.SelectMany(e => e.IsFolder ? e.Children : [e]))
        {
            if (e.Price != null) e.Price.Shipping = shipping.FirstOrDefault(kv => e.Name.Contains(kv.Key)).Value;
            e.GeizhalsHistoryFetched = DateTime.Now.AddHours(-2);
        }
        foreach (var e in tech.Entries)
        {
            if (e.Name.Contains("LG Ultra")) { e.Priority = 3; e.Note = "For the desk upgrade – wait for Black Friday"; }
            if (e.Name.Contains("Sony WH")) e.Priority = 2;
            if (e.IsFolder) e.IsExpanded = false;
        }
        var ssd = tech.Entries.FirstOrDefault(e => e.Name.Contains("Samsung SSD"));
        if (ssd != null) ssd.ExtraPercent = null;

        DemoProduct(tech, "Logitech MX Master 3S Graphite", "2814827", "https://gzhls.at/pix/cd/21/cd2119b36f4ba3ad-m.webp", 89.90m, 0m, "Amazon", 54, rnd);

        var birthday = new Wishlist
        {
            Name = "Birthday",
            Description = "Ideas for 12 March",
            Decor = new WishlistDecor { Cover = "Sunset", Icon = "Gift", Pattern = "Confetti", Ranked = true, TintedCards = true },
        };
        DemoProduct(birthday, "Nintendo Switch 2 schwarz", "3461948", "https://gzhls.at/pix/ab/99/ab993936b6bdf411-m.webp", 469.00m, 0m, "Otto", 41, rnd, priority: 3);
        DemoProduct(birthday, "LEGO Creator Expert - Titanic (10294)", "2631240", "https://gzhls.at/pix/47/30/47308e6f5dd97a93-m.webp", 529.99m, 0m, "Alza", 33, rnd, priority: 2);
        DemoProduct(birthday, "Amazon Kindle Paperwhite 2024", "3334089", "https://gzhls.at/pix/a7/b2/a7b2e2718da2e4c1-m.webp", 159.99m, 0m, "Amazon", 18, rnd, priority: 1);
        birthday.Entries.Add(new WishEntry
        {
            Kind = EntryKind.Product, Name = "Hario V60 Coffee Drip Kit", ProductUrl = "https://www.example-coffee-shop.de/hario-v60-kit",
            Price = new PriceSnapshot { Price = 34.90m, Shipping = 4.90m, Shop = "example-coffee-shop.de", ShopUrl = "https://www.example-coffee-shop.de/hario-v60-kit", Updated = DateTime.Now.AddMinutes(-12) },
            Note = "The white ceramic one", Priority = 1,
        });
        book.Lists.Add(birthday);
        settings.LastListId = tech.Id;

        WishStorage.Save(Path.Combine(Storage.DataDir, "wishlists.json"), book);
        Storage.SaveData(data);
        Storage.SaveSettings(settings);
    }

    private static void DemoProduct(Wishlist list, string name, string id, string img, decimal price, decimal shipping, string shop, int offers, Random rnd, int priority = 0)
    {
        var e = new WishEntry
        {
            Kind = EntryKind.Product, Name = name, GeizhalsId = id, ProductUrl = $"https://geizhals.de/x-a{id}.html", ImageUrl = img, Priority = priority,
            Price = new PriceSnapshot { Price = price, Shipping = shipping, Shop = shop, ShopUrl = $"https://geizhals.de/x-a{id}.html#offerlist", OfferCount = offers, Updated = DateTime.Now.AddMinutes(-12) },
            LastChecked = DateTime.Now.AddMinutes(-12), GeizhalsHistoryFetched = DateTime.Now.AddHours(-2), Added = DateTime.Now.AddDays(-40),
        };
        decimal p = price * 1.08m;
        for (int d = 90; d > 0; d -= 5)
        {
            if (rnd.NextDouble() < 0.5) p = Math.Round(Math.Clamp(p + price * (decimal)(rnd.NextDouble() - 0.55) * 0.05m, price * 0.97m, price * 1.12m), 2);
            e.History.Add(new PricePoint { Time = DateTime.Now.AddDays(-d), A = p });
        }
        // An earlier sale below today's price, so not everything is an all-time low
        e.History[e.History.Count / 2].A = Math.Round(price * 0.95m, 2);
        e.History.Add(new PricePoint { Time = DateTime.Now.AddMinutes(-12), A = price });
        list.Entries.Add(e);
    }
}
