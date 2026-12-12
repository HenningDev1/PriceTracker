using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PriceTracker.Models;
using PriceTracker.Services;
using PriceTracker.Wishlists.Models;
using PriceTracker.Wishlists.Services;

namespace PriceTracker.Wishlists.ViewModels;

public abstract class ViewModelBase : ObservableObject;

public static class Money
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("de-DE");
    public static string Format(decimal value) => value.ToString("#,##0.00 €", Culture);
    public static string Format(decimal? value) => value is { } v ? Format(v) : "–";
}

/// <summary>A product or a folder in a wishlist.</summary>
public sealed partial class EntryViewModel : ViewModelBase
{
    public WishEntry Model { get; }
    public WishlistViewModel Owner { get; }
    public EntryViewModel? Parent { get; set; }
    public ObservableCollection<EntryViewModel> Children { get; } = [];

    [ObservableProperty] private Bitmap? _image;
    [ObservableProperty] private bool _isRefreshing;
    [ObservableProperty] private string? _error;

    public EntryViewModel(WishEntry model, WishlistViewModel owner, EntryViewModel? parent = null)
    {
        Model = model;
        Owner = owner;
        Parent = parent;
        foreach (var c in model.Children) Children.Add(new EntryViewModel(c, owner, this));
        Children.CollectionChanged += (_, _) => RaiseFolderChanged();
        _ = LoadImageAsync();
    }

    public bool IsFolder => Model.IsFolder;
    public bool IsProduct => !Model.IsFolder;
    public bool IsChild => Parent is not null;

    public string Name
    {
        get => Model.Name;
        set
        {
            if (Model.Name == value) return;
            Model.Name = value;
            Model.CustomName = true; // renamed by the user: refreshes keep it
            OnPropertyChanged();
            Owner.Changed();
        }
    }

    public string Note
    {
        get => Model.Note;
        set
        {
            if (Model.Note == value) return;
            Model.Note = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasNote));
            Owner.Changed();
        }
    }

    public bool HasNote => !string.IsNullOrWhiteSpace(Model.Note);

    public int Priority
    {
        get => Model.Priority;
        set
        {
            Model.Priority = Math.Clamp(value, 0, 3);
            OnPropertyChanged();
            OnPropertyChanged(nameof(PriorityText));
            OnPropertyChanged(nameof(HasPriority));
            Owner.Changed();
        }
    }

    public bool HasPriority => Model.Priority > 0;
    public string PriorityText => new('♥', Model.Priority);

    public bool IsExpanded
    {
        get => Model.IsExpanded;
        set
        {
            if (Model.IsExpanded == value) return;
            Model.IsExpanded = value;
            OnPropertyChanged();
            Owner.Changed(structural: false);
        }
    }

    // ------------------------------------------------------------------ price

    private static bool WithShipping => SettingsService.Current.CheapestIncludesShipping;

    /// <summary>For a folder: the child with the cheapest price.</summary>
    public EntryViewModel? CheapestChild => Children
        .Where(c => c.EffectivePrice is not null)
        .OrderBy(c => WithShipping ? c.EffectivePrice!.Total : c.EffectivePrice!.Price)
        .FirstOrDefault();

    /// <summary>Price snapshot of the product (with the user's corrections), or of the cheapest product for a folder.</summary>
    public PriceSnapshot? EffectivePrice => IsFolder ? CheapestChild?.EffectivePrice : Adjusted(Model, Model.Price);

    /// <summary>Applies a hand-set price, shipping cost or surcharge (e.g. VAT) on top of the live price.</summary>
    internal static PriceSnapshot? Adjusted(WishEntry m, PriceSnapshot? live)
    {
        if (!m.HasAdjustments) return live;
        decimal? price = m.ManualPrice
            ?? (live is null ? null : Math.Round(live.Price * (1 + (m.ExtraPercent ?? 0) / 100m), 2, MidpointRounding.AwayFromZero));
        if (price is null) return null; // only shipping set, but no price known
        return new PriceSnapshot
        {
            Price = price.Value,
            Shipping = m.ManualShipping ?? live?.Shipping,
            Shop = live?.Shop is { Length: > 0 } s ? s : "Your price",
            ShopUrl = live?.ShopUrl ?? m.ProductUrl ?? "",
            Availability = live?.Availability ?? "",
            OfferCount = live?.OfferCount ?? 0,
            Updated = live?.Updated ?? DateTime.Now,
        };
    }

    public bool IsAdjusted => !IsFolder ? Model.HasAdjustments : CheapestChild?.IsAdjusted == true;

    /// <summary>Tooltip of the small pencil shown next to edited prices.</summary>
    public string? AdjustNote
    {
        get
        {
            var m = IsFolder ? CheapestChild?.Model : Model;
            if (m is null || !m.HasAdjustments) return null;
            var parts = new List<string>();
            if (m.ManualPrice is { } price) parts.Add($"price set to {Money.Format(price)}");
            else if (m.ExtraPercent is > 0 and var pct) parts.Add($"{pct.ToString("0.##", Money.Culture)} % VAT/fees added");
            if (m.ManualShipping is { } ship) parts.Add(ship == 0 ? "free shipping" : $"shipping set to {Money.Format(ship)}");
            return "Edited: " + string.Join(", ", parts);
        }
    }

    /// <summary>The small line under the total: "60,00 € + 6,00 € shipping" (or just "free shipping",
    /// since the total then is the price).</summary>
    public string? BreakdownText => EffectivePrice is { } p
        ? p.Shipping switch { null => "shipping unknown", 0 => "free shipping", var s => Money.Format(p.Price) + " + " + Money.Format(s.Value) + " shipping" }
        : null;

    /// <summary>Called after the user edited price, shipping or surcharge.</summary>
    public void PriceEdited()
    {
        Error = null;
        RaisePrice();
        Owner.Changed(structural: false);
        Owner.RaiseTotals();
    }

    public bool HasPrice => EffectivePrice is not null;
    public string PriceText => EffectivePrice is { } p ? Money.Format(p.Price) : IsRefreshing ? "…" : "–";
    public string? ShippingText => EffectivePrice is { } p
        ? p.Shipping switch { null => "shipping unknown", 0 => "free shipping", var s => "+ " + Money.Format(s.Value) + " shipping" }
        : null;
    public bool IsFreeShipping => EffectivePrice?.Shipping == 0;
    /// <summary>Price including shipping – the big number on cards.</summary>
    public string TotalText => EffectivePrice is { } p ? Money.Format(p.Total) : IsRefreshing ? "…" : "–";
    public string ShopText => EffectivePrice is { } p
        ? (IsFolder ? $"{CheapestChild?.Name} · " : "") + p.Shop
        : Error ?? (IsRefreshing ? "Fetching price…" : IsFolder ? "No prices yet" : "No offers");
    public string? AvailabilityText => EffectivePrice?.Availability is { Length: > 0 } a ? a : null;
    public string OffersText => EffectivePrice is { OfferCount: > 0 } p ? (p.OfferCount == 1 ? "1 offer" : $"{p.OfferCount} offers") : "";
    public string FolderCountText => Children.Count == 1 ? "1 version" : $"{Children.Count} versions";
    public string FolderPrefix => IsFolder ? "from" : "";

    /// <summary>True when the last refresh found a new all-time low.</summary>
    public bool PriceDropped => !IsFolder && _droppedThisSession;
    private bool _droppedThisSession;

    /// <summary>Up to three product images for the folder thumbnail.</summary>
    public IReadOnlyList<Bitmap> PreviewImages => Children.Select(c => c.Image).OfType<Bitmap>().Take(3).ToList();
    public Bitmap? PreviewImage => IsFolder ? (CheapestChild?.Image ?? PreviewImages.FirstOrDefault()) : Image;

    public string? Url => Model.ProductUrl;
    public bool IsShopLink => Model.IsShopLink;

    private static string ShopName(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var u) ? (u.Host.StartsWith("www.") ? u.Host[4..] : u.Host) : "the page";

    partial void OnImageChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(PreviewImage));
        Parent?.RaiseFolderChanged();
    }

    partial void OnIsRefreshingChanged(bool value) => RaisePrice();
    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(ShopText));

    public void RaisePrice()
    {
        OnPropertyChanged(nameof(EffectivePrice));
        OnPropertyChanged(nameof(HasPrice));
        OnPropertyChanged(nameof(PriceText));
        OnPropertyChanged(nameof(ShippingText));
        OnPropertyChanged(nameof(IsFreeShipping));
        OnPropertyChanged(nameof(TotalText));
        OnPropertyChanged(nameof(ShopText));
        OnPropertyChanged(nameof(AvailabilityText));
        OnPropertyChanged(nameof(OffersText));
        OnPropertyChanged(nameof(PriceDropped));
        OnPropertyChanged(nameof(IsAdjusted));
        OnPropertyChanged(nameof(AdjustNote));
        OnPropertyChanged(nameof(BreakdownText));
        Parent?.RaiseFolderChanged();
    }

    public void RaiseFolderChanged()
    {
        if (!IsFolder) return;
        OnPropertyChanged(nameof(CheapestChild));
        OnPropertyChanged(nameof(FolderCountText));
        OnPropertyChanged(nameof(PreviewImages));
        OnPropertyChanged(nameof(PreviewImage));
        RaisePrice();
        RaiseTracking();
        Owner.RaiseTotals();
    }

    private async Task LoadImageAsync()
    {
        if (IsFolder || Model.ImageUrl is null) return;
        Image = await ImageCache.GetAsync(Model.ImageUrl);
    }

    // ------------------------------------------------------------------ refresh

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (IsFolder)
        {
            await Task.WhenAll(Children.ToList().Select(c => c.RefreshAsync(ct)));
            return;
        }
        if (Model.GeizhalsId is null && !Model.IsShopLink) return;
        IsRefreshing = true;
        Error = null;
        try
        {
            if (Model.IsShopLink)
            {
                var page = await LinkImporter.GetAsync(Model.ProductUrl!, ct);
                // A shop that blocked us this time: keep the last known price and picture
                if (page.Offers.Count == 0 && page.ImageUrl is null && Model.Price is not null)
                    Error = null;
                else
                    Apply(page);
                return;
            }
            var info = await GeizhalsClient.Shared.GetProductAsync(Model.GeizhalsId!, Model.ProductUrl, ct);
            Apply(info);
            await LoadHistoryAsync(ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Error = e is GeizhalsException ? e.Message : "Couldn't read the price.";
            Model.LastError = Error;
            Model.LastChecked = DateTime.Now;
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    /// <summary>Reads Geizhals' long-term price history (through the built-in browser; set by the app).</summary>
    public static Func<string, CancellationToken, Task<List<PricePoint>?>>? HistoryFetcher { get; set; }

    /// <summary>Geizhals' own history is daily data: fetched at most every 20 hours per product.</summary>
    public bool HistoryDue => IsProduct && Model.GeizhalsId is not null && Model.ProductUrl is { Length: > 0 }
        && (Model.GeizhalsHistoryFetched is null || DateTime.Now - Model.GeizhalsHistoryFetched > TimeSpan.FromHours(20));

    /// <summary>Loads Geizhals' price history when it's due; returns true when one was stored.</summary>
    public async Task<bool> LoadHistoryAsync(CancellationToken ct = default)
    {
        if (!HistoryDue || HistoryFetcher is not { } fetch) return false;
        try
        {
            var h = await fetch(Model.ProductUrl!, ct);
            if (h is not { Count: > 0 }) return false;
            Model.GeizhalsHistory = h;
            Model.GeizhalsHistoryFetched = DateTime.Now;
            RaiseTracking();
            Owner.Changed(structural: false);
            return true;
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; /* optional – tried again next refresh */ }
    }

    /// <summary>Stores the cheapest offer of freshly loaded product info.</summary>
    public void Apply(ProductInfo info)
    {
        var best = info.Cheapest(WithShipping);
        Model.ProductUrl = info.Url;
        // Keep the Geizhals name current (it also repairs short names from older versions),
        // unless the user gave the item a name of their own.
        // (Shop pages keep the name from when the item was added – page titles change too often.)
        if (!Model.CustomName && !info.IsShopLink && !string.IsNullOrWhiteSpace(info.Name)) Model.Name = info.Name;
        if (info.ImageUrl is not null && info.ImageUrl != Model.ImageUrl)
        {
            Model.ImageUrl = info.ImageUrl;
            _ = LoadImageAsync();
        }
        if (!info.IsShopLink)
        {
            Model.UsedPrice = info.Used?.Price;
            Model.UsedLabel = info.Used?.Label;
            Model.UsedUrl = info.Used?.Url;
        }
        Model.LastChecked = DateTime.Now;
        Model.LastError = best is null ? (info.IsShopLink ? $"No price found on {ShopName(info.Url)}" : "No offers right now") : null;
        // Price Tracker's own record: A = cheapest new price, B = cheapest used price
        Tracker.Record(Model.History, best?.Price, Model.UsedPrice);
        if (best is null)
        {
            Model.Price = null;
            Error = info.IsShopLink ? $"No price found on {ShopName(info.Url)}" : "No offers right now";
        }
        else
        {
            var previousLow = Model.LowestSeen;
            Model.Price = new PriceSnapshot
            {
                Price = best.Price,
                Shipping = best.Shipping,
                Shop = best.Shop,
                ShopUrl = best.ShopUrl,
                Availability = best.Availability,
                OfferCount = info.Offers.Count,
                Updated = DateTime.Now,
            };
            _droppedThisSession = previousLow is { } low && best.Total < low;
            if (previousLow is null || best.Total < previousLow) Model.LowestSeen = best.Total;
            Error = null;
        }
        OnPropertyChanged(nameof(Name));
        RaisePrice();
        RaiseTracking();
        Owner.Changed(structural: false);
    }

    // ------------------------------------------------------------------ price tracking (history, used offers, deals)

    /// <summary>The product in the shape Price Tracker's deal rules and charts work with.</summary>
    public ItemEntry AsItem() => WishTracking.AsItem(Model);

    private List<DealInfo>? _deals;
    /// <summary>Deals for this product (or every version of a folder).</summary>
    public List<DealInfo> Deals => _deals ??= IsFolder
        ? Children.SelectMany(c => c.Deals).ToList()
        : Model.GeizhalsId is null && !Model.IsShopLink ? [] : DealRules.ForItem(AsItem(), SettingsService.Current);
    public bool IsDeal => Deals.Count > 0;
    public string? DealBadge => IsFolder && Children.Count(c => c.IsDeal) > 1
        ? $"{Children.Count(c => c.IsDeal)} deals"
        : Deals.OrderByDescending(d => d.Score).FirstOrDefault()?.Badge;
    public string DealReasons => IsFolder
        ? string.Join('\n', Children.Where(c => c.IsDeal).Select(c => $"{c.Name}: {c.DealReasons.Replace('\n', ';')}"))
        : string.Join('\n', Deals.Select(d => d.Reason));

    /// <summary>Cheapest used / refurbished offer (of the product, or of any version in a folder).</summary>
    public decimal? UsedPrice => IsFolder ? Children.Select(c => c.UsedPrice).Where(p => p.HasValue).Min() : Model.UsedPrice;
    public bool HasUsed => UsedPrice.HasValue;
    public string? UsedText => UsedPrice is { } u ? "used from " + Money.Format(u) : null;

    /// <summary>True when Price Tracker has more than one recorded price, so a chart says something.</summary>
    public bool HasHistory => IsFolder ? Children.Any(c => c.HasHistory)
        : (Model.GeizhalsId is not null || Model.IsShopLink) && (Model.History.Count + Model.GeizhalsHistory.Count) > 0;

    public void RaiseTracking()
    {
        _deals = null;
        OnPropertyChanged(nameof(Deals));
        OnPropertyChanged(nameof(IsDeal));
        OnPropertyChanged(nameof(DealBadge));
        OnPropertyChanged(nameof(DealReasons));
        OnPropertyChanged(nameof(UsedPrice));
        OnPropertyChanged(nameof(HasUsed));
        OnPropertyChanged(nameof(UsedText));
        OnPropertyChanged(nameof(HasHistory));
        Parent?.RaiseTracking();
    }

    [RelayCommand] private void ShowDetails() => Owner.Main.ShowDetails(this);

    // ------------------------------------------------------------------ commands (forwarded to the list)

    [RelayCommand] private void OpenShop() => Owner.OpenShop(this);
    /// <summary>Click on a card: folders open, products go to the cheapest shop.</summary>
    [RelayCommand] private void PrimaryAction() { if (IsFolder) IsExpanded = !IsExpanded; else Owner.OpenShop(this); }
    [RelayCommand] private void OpenGeizhals() => Owner.OpenGeizhals(this);
    [RelayCommand] private Task Refresh() => RefreshAsync();
    [RelayCommand] private void Remove() => Owner.Remove(this);
    [RelayCommand] private void ToggleExpanded() => IsExpanded = !IsExpanded;
    [RelayCommand] private void SetPriority(string? value) => Priority = int.TryParse(value, out var p) ? p : 0;
    [RelayCommand] private void EditNote() => Owner.EditNote(this);
    [RelayCommand] private void Rename() => Owner.RenameEntry(this);
    [RelayCommand] private void EditPrice() => Owner.Main.Overlay = new EditPriceViewModel(this);
    [RelayCommand] private void MoveOut() => Owner.MoveOutOfFolder(this);
    [RelayCommand] private void NewFolderWith() => Owner.NewFolderWith(this);
    [RelayCommand] private void Ungroup() => Owner.Ungroup(this);
    [RelayCommand] private void AddToFolder() => Owner.Search.Target = this;
    [RelayCommand] private void MoveUp() => Owner.Move(this, -1);
    [RelayCommand] private void MoveToTop() => Owner.MoveTo(this, 0);
    [RelayCommand] private void MoveToBottom() => Owner.MoveTo(this, int.MaxValue);

    // ------------------------------------------------------------------ ranking

    /// <summary>1-based place in the list (top level only), 0 when not ranked.</summary>
    public int Rank => Owner.IsRanked && Parent is null ? Owner.Entries.IndexOf(this) + 1 : 0;
    public bool ShowRank => Rank > 0;
    public string RankText => Rank > 0 ? Rank.ToString() : "";
    public bool IsGold => Rank == 1;
    public bool IsSilver => Rank == 2;
    public bool IsBronze => Rank == 3;

    [ObservableProperty] private bool _isDragging;

    public void RaiseRank()
    {
        OnPropertyChanged(nameof(Rank));
        OnPropertyChanged(nameof(ShowRank));
        OnPropertyChanged(nameof(RankText));
        OnPropertyChanged(nameof(IsGold));
        OnPropertyChanged(nameof(IsSilver));
        OnPropertyChanged(nameof(IsBronze));
    }
    [RelayCommand] private void MoveDown() => Owner.Move(this, +1);

    /// <summary>"Move to folder" menu entries – every folder of the list except the current one.</summary>
    public IReadOnlyList<FolderTarget> FolderTargets => Owner.Entries
        .Where(e => e.IsFolder && e != Parent && e != this)
        .Select(f => new FolderTarget(f, this))
        .ToList();

    public bool HasFolderTargets => !IsFolder && FolderTargets.Count > 0;

    public IBrush? CoverSoftBrush => Owner.Cover.SoftBrush;

    public void RaiseDecor()
    {
        OnPropertyChanged(nameof(CoverSoftBrush));
        OnPropertyChanged(nameof(FolderTargets));
        OnPropertyChanged(nameof(HasFolderTargets));
        foreach (var c in Children) c.RaiseDecor();
    }
}

public sealed partial class FolderTarget(EntryViewModel folder, EntryViewModel item)
{
    public string Name => folder.Name;
    [RelayCommand] private void Move() => item.Owner.MoveToFolder(item, folder);
}
