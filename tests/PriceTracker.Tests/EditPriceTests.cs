using Avalonia.Headless.XUnit;
using PriceTracker.Wishlists.Models;
using PriceTracker.Wishlists.Services;
using PriceTracker.Wishlists.ViewModels;
using Xunit;

namespace PriceTracker.Tests;

/// <summary>Hand-set prices, shipping costs and VAT surcharges.</summary>
public sealed class EditPriceTests
{
    private static WishEntry Product(string name, decimal price, decimal? shipping) => new()
    {
        Kind = EntryKind.Product,
        Name = name,
        GeizhalsId = "1",
        ProductUrl = "https://geizhals.de/x-a1.html",
        Price = new PriceSnapshot { Price = price, Shipping = shipping, Shop = "Shop", ShopUrl = "https://geizhals.de/redir/" + name, Updated = DateTime.Now },
    };

    private static WishlistViewModel Setup(params WishEntry[] entries)
    {
        SettingsService.Current.CheapestIncludesShipping = true;
        WishlistStore.Book.Lists.Clear();
        WishlistStore.Book.Lists.Add(new Wishlist { Name = "Test", Entries = [.. entries] });
        return new WishlistsViewModel().Lists.Single();
    }

    [AvaloniaFact]
    public void Sheet_sets_shipping_and_vat_and_totals_follow()
    {
        var list = Setup(Product("Monitor", 100m, null), Product("Mouse", 50m, 0));
        var monitor = list.Entries[0];

        var sheet = new EditPriceViewModel(monitor) { ShippingInput = "5,90", ExtraInput = "19" };
        Assert.Null(sheet.Problem);
        Assert.Equal("119,00 € + 5,90 € shipping  =  124,90 €", sheet.Preview);
        sheet.SaveCommand.Execute(null);

        Assert.Equal(119m, monitor.EffectivePrice!.Price);
        Assert.Equal(5.90m, monitor.EffectivePrice.Shipping);
        Assert.Equal("119,00 €", monitor.PriceText);
        Assert.True(monitor.IsAdjusted);
        Assert.Equal("Edited: 19 % VAT/fees added, shipping set to 5,90 €", monitor.AdjustNote);
        Assert.Equal("124,90 €", monitor.TotalText);
        Assert.Equal("119,00 € + 5,90 € shipping", monitor.BreakdownText);
        Assert.Equal(124.90m + 50m, list.Total);
        Assert.Null(list.Main.Overlay);

        // A refresh brings a new live price; the corrections stay on top of it
        monitor.Apply(new ProductInfo("1", "Monitor", "https://geizhals.de/x-a1.html", null,
            [new Offer(90m, 3m, "Other shop", "https://geizhals.de/redir/x", "", true)]));
        Assert.Equal(107.10m, monitor.EffectivePrice!.Price);
        Assert.Equal(5.90m, monitor.EffectivePrice.Shipping);
        Assert.Equal(90m, monitor.Model.Price!.Price);
    }

    [AvaloniaFact]
    public void Manual_price_works_without_a_live_price_and_can_be_reset()
    {
        var item = new WishEntry { Kind = EntryKind.Product, Name = "Blocked shop item", ProductUrl = "https://www.amazon.de/x/dp/B0" };
        var list = Setup(item);
        var e = list.Entries[0];
        Assert.Null(e.EffectivePrice);

        var sheet = new EditPriceViewModel(e) { PriceInput = "1.299,00", ShippingInput = "0" };
        Assert.False(sheet.ExtraEnabled);
        sheet.SaveCommand.Execute(null);
        Assert.Equal(1299m, e.EffectivePrice!.Price);
        Assert.True(e.IsFreeShipping);
        Assert.Equal("Your price", e.EffectivePrice.Shop);
        Assert.Equal("https://www.amazon.de/x/dp/B0", e.EffectivePrice.ShopUrl);
        Assert.Equal("Edited: price set to 1.299,00 €, free shipping", e.AdjustNote);
        Assert.Equal("free shipping", e.BreakdownText);

        new EditPriceViewModel(e).ResetCommand.Execute(null);
        Assert.False(e.Model.HasAdjustments);
        Assert.Null(e.EffectivePrice);
    }

    [AvaloniaFact]
    public void Folder_uses_corrected_prices_to_pick_the_cheapest()
    {
        var folder = new WishEntry { Kind = EntryKind.Folder, Name = "GPU", Children = [Product("Net price shop", 500m, 0), Product("Normal", 560m, 0)] };
        var list = Setup(folder);
        var f = list.Entries[0];
        Assert.Equal("Net price shop", f.CheapestChild!.Name);

        var net = f.Children[0];
        var sheet = new EditPriceViewModel(net) { ExtraInput = "19" }; // 595 incl. VAT
        sheet.SaveCommand.Execute(null);
        Assert.Equal("Normal", f.CheapestChild!.Name);
        Assert.Equal(560m, f.EffectivePrice!.Price);
    }

    [AvaloniaFact]
    public void Bad_input_is_refused()
    {
        var list = Setup(Product("A", 10m, 1m));
        var sheet = new EditPriceViewModel(list.Entries[0]) { PriceInput = "abc" };
        Assert.NotNull(sheet.Problem);
        Assert.False(sheet.SaveCommand.CanExecute(null));
        sheet.PriceInput = "0";
        Assert.NotNull(sheet.Problem);
        sheet.PriceInput = "";
        sheet.ExtraInput = "250";
        Assert.NotNull(sheet.Problem);
        sheet.ExtraInput = "20";
        Assert.True(sheet.SaveCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("499", "499")]
    [InlineData("499,90", "499.90")]
    [InlineData("4.99", "4.99")]
    [InlineData("1.299,00", "1299")]
    [InlineData("1.299", "1299")]
    [InlineData("€ 5", "5")]
    [InlineData("0", "0")]
    [InlineData("1.299,-", "1299")]
    public void Amounts_in_german_or_english_notation(string text, string expected)
    {
        Assert.True(EditPriceViewModel.TryAmount(text, out var v));
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), v);
    }
}
