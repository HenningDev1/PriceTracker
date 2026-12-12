using Avalonia.Headless.XUnit;
using PriceTracker.Wishlists.Models;
using PriceTracker.Wishlists.Services;
using PriceTracker.Wishlists.ViewModels;
using Xunit;

namespace PriceTracker.Tests;

public sealed class WishlistTests
{
    private static WishEntry Product(string name, decimal price, decimal? shipping, string shop = "Shop") => new()
    {
        Kind = EntryKind.Product,
        Name = name,
        GeizhalsId = "1",
        ProductUrl = "https://geizhals.de/x-a1.html",
        Price = new PriceSnapshot { Price = price, Shipping = shipping, Shop = shop, ShopUrl = "https://geizhals.de/redir/" + name, Updated = DateTime.Now },
    };

    private static WishlistViewModel Setup(params WishEntry[] entries)
    {
        SettingsService.Current.CheapestIncludesShipping = true;
        WishlistStore.Book.Lists.Clear();
        var model = new Wishlist { Name = "Test", Entries = [.. entries] };
        WishlistStore.Book.Lists.Add(model);
        return new WishlistsViewModel().Lists.Single();
    }

    [AvaloniaFact]
    public void Folder_price_is_its_cheapest_version()
    {
        var folder = new WishEntry
        {
            Kind = EntryKind.Folder,
            Name = "RTX 5070",
            Children = [Product("Asus", 649, 0), Product("MSI", 629, 9.99m), Product("Zotac", 635, 0)],
        };
        var list = Setup(folder, Product("Mouse", 49.90m, 4.90m));
        var f = list.Entries[0];

        Assert.True(f.IsFolder);
        Assert.Equal("Zotac", f.CheapestChild!.Name); // 635 < 629 + 9.99
        Assert.Equal(635m, f.EffectivePrice!.Price);
        Assert.Equal("3 versions", f.FolderCountText);
        Assert.Equal(635m + 49.90m + 4.90m, list.Total);

        SettingsService.Current.CheapestIncludesShipping = false;
        Assert.Equal("MSI", f.CheapestChild!.Name);
        SettingsService.Current.CheapestIncludesShipping = true;
    }

    [AvaloniaFact]
    public void Items_move_in_and_out_of_folders()
    {
        var list = Setup(Product("A", 10, 0), Product("B", 20, 0));
        var folder = list.AddFolder("Group");
        var a = list.Entries.Single(e => e.Name == "A");

        list.MoveToFolder(a, folder);
        Assert.Contains(a, folder.Children);
        Assert.DoesNotContain(a, list.Entries);
        Assert.Same(folder, a.Parent);
        Assert.Equal(["A"], list.Model.Entries.Single(e => e.IsFolder).Children.Select(c => c.Name));

        list.MoveOutOfFolder(a);
        Assert.Contains(a, list.Entries);
        Assert.Empty(folder.Children);
        Assert.Null(a.Parent);

        list.MoveToFolder(a, folder);
        list.Ungroup(folder);
        Assert.DoesNotContain(folder, list.Entries);
        Assert.Equal(["A", "B"], list.Entries.Select(e => e.Name).OrderBy(n => n));
    }

    [AvaloniaFact]
    public void Sort_by_price_puts_cheapest_first()
    {
        var list = Setup(Product("Mid", 50, 0), Product("Cheap", 5, 1), Product("Expensive", 500, 0));
        list.SortCommand.Execute("Price");
        Assert.Equal(["Cheap", "Mid", "Expensive"], list.Entries.Select(e => e.Name));
        Assert.Equal(["Cheap", "Mid", "Expensive"], list.Model.Entries.Select(e => e.Name));
    }

    [AvaloniaFact]
    public async Task Exports_every_file_format()
    {
        var folder = new WishEntry { Kind = EntryKind.Folder, Name = "GPUs", Children = [Product("Asus", 649, 0), Product("MSI", 629, 9.99m)] };
        var list = Setup(folder, Product("Mouse | Pro", 49.90m, 4.90m));
        list.Entries[1].Note = "black";
        var dir = Directory.CreateTempSubdirectory("WishlistExport").FullName;
        var options = new ExportOptions(IncludeImages: false, IncludeLinks: true, IncludeNotes: true);

        foreach (var ext in new[] { "txt", "md", "csv", "html", "json", "pdf" })
        {
            var path = Path.Combine(dir, "list." + ext);
            await ExportService.ExportAsync(list, ext, path, options);
            Assert.True(new FileInfo(path).Length > 100, ext);
        }

        var txt = File.ReadAllText(Path.Combine(dir, "list.txt"));
        Assert.Contains("GPUs", txt);
        Assert.Contains("from 629,00 €", txt); // MSI: 629 + 9.99 shipping beats 649
        Assert.Contains("Note: black", txt);
        Assert.Contains("+ 4,90 € shipping", txt);
        Assert.Contains("Mouse \\| Pro", File.ReadAllText(Path.Combine(dir, "list.md")));
        Assert.Contains("\"Mouse | Pro\"", File.ReadAllText(Path.Combine(dir, "list.csv")));
        Assert.Equal("%PDF", File.ReadAllText(Path.Combine(dir, "list.pdf"))[..4]);

        var imported = ExportService.Import(Path.Combine(dir, "list.json"));
        Assert.Equal("Test", imported.Single().Name);
        Assert.Equal(2, imported.Single().Entries.Count);
        Assert.NotEqual(list.Model.Id, imported.Single().Id);
        Directory.Delete(dir, true);
    }

    [AvaloniaFact]
    public void Refresh_repairs_short_names_but_keeps_renames()
    {
        var list = Setup(Product("Citrus, A18 Pro, 256GB", 679, 0), Product("Old name", 10, 0));
        var info = new ProductInfo("1", "Apple MacBook Neo, Citrus, A18 Pro, 256GB", "https://geizhals.de/x-a1.html", null,
            [new Offer(679, 0, "Shop", "https://geizhals.de/redir/x", "", true)]);

        list.Entries[0].Apply(info);
        Assert.Equal("Apple MacBook Neo, Citrus, A18 Pro, 256GB", list.Entries[0].Name);

        list.Entries[1].Name = "My laptop";
        list.Entries[1].Apply(info);
        Assert.Equal("My laptop", list.Entries[1].Name);
    }

    [AvaloniaFact]
    public async Task Ranked_lists_export_their_ranks()
    {
        var list = Setup(Product("Laptop", 679, 0), Product("Game", 59, 0));
        list.Decor.Ranked = true;
        list.RaiseDecor();
        list.Entries[1].MoveToTopCommand.Execute(null);
        Assert.Equal(["Game", "Laptop"], list.Entries.Select(e => e.Name));

        var options = new ExportOptions(false, false, false);
        Assert.Contains("#1 Game", ExportService.ToText(list, options));
        Assert.Contains("#2 Laptop", ExportService.ToText(list, options));
        Assert.Contains("**#1**", ExportService.ToMarkdown(list, options));
        Assert.StartsWith("Rank;", ExportService.ToCsv(list));
        Assert.Contains("1;Product;\"\";\"Game\"", ExportService.ToCsv(list));
        var html = await ExportService.ToHtmlAsync(list, options);
        Assert.Contains("class=\"rank r1\">1<", html);
    }

    [Fact]
    public void Folder_name_guess_is_short()
        => Assert.Equal("ASUS Prime GeForce RTX", WishlistViewModel.FolderNameFor("ASUS Prime GeForce RTX 5070 Ti OC, 16GB GDDR7"));
}
