using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PriceTracker.Wishlists.Models;

namespace PriceTracker.Wishlists.ViewModels;

/// <summary>
/// Sheet for correcting a product's price: a fixed price, a fixed shipping cost and/or a percentage
/// added to the live price (VAT on net prices, customs, fees). Empty fields keep the live values.
/// </summary>
public sealed partial class EditPriceViewModel : ViewModelBase
{
    private readonly EntryViewModel _entry;

    public EditPriceViewModel(EntryViewModel entry)
    {
        _entry = entry;
        var m = entry.Model;
        _priceInput = Show(m.ManualPrice);
        _shippingInput = Show(m.ManualShipping);
        _extraInput = m.ExtraPercent is { } p ? p.ToString("0.##", Money.Culture) : "";
    }

    public string Name => _entry.Name;
    private PriceSnapshot? Live => _entry.Model.Price;

    public string LiveText => Live is { } p
        ? $"Live price at {p.Shop}: {Money.Format(p.Price)}" + p.Shipping switch
        {
            null => ", shipping unknown",
            0 => ", free shipping",
            var s => $" + {Money.Format(s.Value)} shipping",
        }
        : "No live price for this item – enter one yourself.";

    public string PricePlaceholder => Live is { } p ? Money.Format(p.Price) + " (live)" : "e.g. 499,00";
    public string ShippingPlaceholder => Live?.Shipping is { } s ? Money.Format(s) + " (live)" : "unknown – e.g. 4,99 or 0";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview), nameof(Problem), nameof(ExtraEnabled))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _priceInput;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview), nameof(Problem))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _shippingInput;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview), nameof(Problem))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _extraInput;

    /// <summary>A surcharge only applies to the live price, not to a price typed in by hand.</summary>
    public bool ExtraEnabled => string.IsNullOrWhiteSpace(PriceInput);

    [RelayCommand] private void SetExtra(string? percent) => ExtraInput = percent ?? "";

    public string? Problem
    {
        get
        {
            if (!TryAmount(PriceInput, out var price) || price == 0) return "Enter the price as a number, e.g. 499,90.";
            if (!TryAmount(ShippingInput, out _)) return "Enter the shipping as a number, e.g. 4,99 or 0 for free shipping.";
            if (!TryAmount(ExtraInput, out var pct) || pct > 100) return "Enter the surcharge in percent, e.g. 19.";
            return null;
        }
    }

    public string Preview
    {
        get
        {
            if (Problem is not null || Build() is not { } m) return "";
            var p = EntryViewModel.Adjusted(m, Live);
            if (p is null) return "Enter a price to see the total.";
            var ship = p.Shipping switch { null => " + shipping unknown", 0 => ", free shipping", var s => $" + {Money.Format(s.Value)} shipping" };
            return $"{Money.Format(p.Price)}{ship}  =  {Money.Format(p.Total)}";
        }
    }

    private bool CanSave() => Problem is null;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (Build() is not { } m) return;
        _entry.Model.ManualPrice = m.ManualPrice;
        _entry.Model.ManualShipping = m.ManualShipping;
        _entry.Model.ExtraPercent = m.ExtraPercent;
        _entry.PriceEdited();
        _entry.Owner.Main.CloseOverlay();
    }

    [RelayCommand]
    private void Reset()
    {
        _entry.Model.ManualPrice = null;
        _entry.Model.ManualShipping = null;
        _entry.Model.ExtraPercent = null;
        _entry.PriceEdited();
        _entry.Owner.Main.CloseOverlay();
        _entry.Owner.Main.Toast("Back to the live price");
    }

    public bool HasAdjustments => _entry.Model.HasAdjustments;

    [RelayCommand] private void Cancel() => _entry.Owner.Main.CloseOverlay();

    /// <summary>The entered values as a throwaway entry (for the preview and for saving).</summary>
    private WishEntry? Build()
    {
        if (!TryAmount(PriceInput, out var price) || !TryAmount(ShippingInput, out var ship) || !TryAmount(ExtraInput, out var pct)) return null;
        return new WishEntry
        {
            ProductUrl = _entry.Model.ProductUrl,
            ManualPrice = price,
            ManualShipping = ship,
            ExtraPercent = price is null && pct is > 0 ? pct : null,
        };
    }

    private static string Show(decimal? v) => v is { } d ? d.ToString("0.00", Money.Culture) : "";

    /// <summary>Reads "499", "499,90", "1.299,00", "4.99", "0", "€ 5" – empty means "not set".</summary>
    internal static bool TryAmount(string? text, out decimal? value)
    {
        value = null;
        var s = (text ?? "").Replace("€", "").Replace("%", "").Replace(" ", "").Replace(" ", "").Trim();
        if (s.Length == 0) return true;
        if (s.EndsWith(",-")) s = s[..^2];
        int lastDot = s.LastIndexOf('.'), lastComma = s.LastIndexOf(',');
        if (lastDot >= 0 && lastComma >= 0)
            s = lastComma > lastDot ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
        else if (lastComma >= 0)
            s = s.Replace(',', '.');
        else if (s.Count(c => c == '.') > 1 || (lastDot >= 0 && s.Length - lastDot - 1 == 3))
            s = s.Replace(".", ""); // "1.299" = German thousands
        if (!decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) || d < 0) return false;
        value = d;
        return true;
    }
}
