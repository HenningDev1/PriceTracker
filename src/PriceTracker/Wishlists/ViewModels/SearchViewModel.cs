using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PriceTracker.Wishlists.Services;

namespace PriceTracker.Wishlists.ViewModels;

/// <summary>Type-to-add: Geizhals autocomplete with pictures and prices.</summary>
public sealed partial class SearchViewModel : ViewModelBase
{
    private readonly WishlistViewModel _list;
    private CancellationTokenSource? _cts;
    internal static readonly ConcurrentDictionary<string, ProductInfo> ProductCache = new();
    internal static readonly ConcurrentDictionary<string, VariantInfo> VariantCache = new();

    public ObservableCollection<SearchResultViewModel> Results { get; } = [];

    [ObservableProperty] private string _query = "";
    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _message;
    [ObservableProperty] private string _busyText = "Searching Geizhals…";
    [ObservableProperty] private SearchResultViewModel? _highlighted;

    /// <summary>Folder that new products go into (null = top level).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTarget), nameof(Placeholder))]
    private EntryViewModel? _target;

    public bool HasTarget => Target is not null;
    public string Placeholder => Target is null ? "Add a product – type its name or paste a link from any shop" : $"Add a version to “{Target.Name}”…";

    public SearchViewModel(WishlistViewModel list) => _list = list;

    partial void OnHighlightedChanged(SearchResultViewModel? value)
    {
        foreach (var r in Results) r.IsHighlighted = r == value;
    }

    partial void OnQueryChanged(string value)
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        if (value.Trim().Length < 2)
        {
            Results.Clear();
            IsOpen = false;
            Message = null;
            return;
        }
        _ = RunAsync(value, ct);
    }

    partial void OnTargetChanged(EntryViewModel? value)
    {
        if (value is not null) _list.Main.FocusSearch?.Invoke();
    }

    [RelayCommand] private void ClearTarget() => Target = null;

    private async Task RunAsync(string query, CancellationToken ct)
    {
        try
        {
            await Task.Delay(280, ct); // debounce typing
            IsBusy = true;
            IsOpen = true;
            Message = null;

            // A pasted Geizhals link adds that exact product / variant
            if (LinkRegex().Match(query) is { Success: true } link)
            {
                var kind = link.Groups[1].Value == "a" ? SearchHitKind.Product : SearchHitKind.Variant;
                Show([new SearchHit(kind, link.Groups[2].Value, "Product from link", null)], ct);
                return;
            }

            // A link to any other shop: read name, picture and price from that page,
            // and offer the same product on Geizhals if it's found there
            if (LinkImporter.AsShopLink(query) is { } shopLink)
            {
                BusyText = $"Reading {shopLink.Host}…";
                var info = await LinkImporter.GetAsync(shopLink.ToString(), ct);
                ct.ThrowIfCancellationRequested();
                ProductCache[info.Id] = info;
                var found = new List<SearchHit> { new(SearchHitKind.Link, info.Id, info.Name, info.ImageUrl) };
                Show(found, ct);
                try
                {
                    // "Garmin fēnix 8 - 47 mm, AMOLED" → "Garmin fenix 8 47mm": Geizhals' autocomplete wants plain words
                    var plain = new string(info.Name.Normalize(System.Text.NormalizationForm.FormD)
                        .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                        .Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray());
                    plain = Regex.Replace(plain, @"(\d+)\s+(mm|cm|gb|tb|zoll)\b", "$1$2", RegexOptions.IgnoreCase);
                    var words = string.Join(' ', plain.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(4));
                    var also = await GeizhalsClient.Shared.SearchAsync(words, ct);
                    ct.ThrowIfCancellationRequested();
                    foreach (var h in also.Take(3)) Results.Add(new SearchResultViewModel(h, this));
                    foreach (var r in Results.Skip(1)) _ = r.LoadDetailsAsync(ct);
                }
                catch (OperationCanceledException) { throw; }
                catch { /* the shop result alone is fine */ }
                return;
            }
            BusyText = "Searching Geizhals…";

            var hits = await GeizhalsClient.Shared.SearchAsync(query, ct);
            ct.ThrowIfCancellationRequested();
            Show(hits, ct);
            if (hits.Count == 0) Message = "No products found on Geizhals.";
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Results.Clear();
            Message = e is GeizhalsException ? e.Message : "Search failed.";
        }
        finally
        {
            if (!ct.IsCancellationRequested) IsBusy = false;
        }
    }

    private void Show(IReadOnlyList<SearchHit> hits, CancellationToken ct)
    {
        Results.Clear();
        foreach (var h in hits.Take(8)) Results.Add(new SearchResultViewModel(h, this));
        Highlighted = Results.FirstOrDefault();
        // Prices for the first few results, loaded in the background
        foreach (var r in Results.Take(5)) _ = r.LoadDetailsAsync(ct);
    }

    public void Close()
    {
        _cts?.Cancel();
        IsOpen = false;
        IsBusy = false;
    }

    public void MoveHighlight(int delta)
    {
        if (Results.Count == 0) return;
        var i = Highlighted is null ? -1 : Results.IndexOf(Highlighted);
        Highlighted = Results[Math.Clamp(i + delta, 0, Results.Count - 1)];
    }

    public Task AddHighlightedAsync() => Highlighted is { } h ? AddAsync(h, asFolder: h.IsVariant) : Task.CompletedTask;

    internal async Task AddAsync(SearchResultViewModel r, bool asFolder)
    {
        var target = Target;
        Query = "";
        Close();
        try
        {
            if (r.Hit.Kind == SearchHitKind.Link)
            {
                var info = ProductCache.TryGetValue(r.Hit.Id, out var page) ? page : await LinkImporter.GetAsync(r.Hit.Id);
                _list.AddProduct(info, target);
                return;
            }
            if (r.Hit.Kind == SearchHitKind.Product)
            {
                if (ProductCache.TryGetValue(r.Hit.Id, out var cached))
                    _list.AddProduct(cached, target);
                else
                    _list.AddPending(r.Hit.Id, r.Name, r.Hit.ImageUrl, target);
                return;
            }

            var variant = VariantCache.TryGetValue(r.Hit.Id, out var v) ? v : await GeizhalsClient.Shared.GetVariantAsync(r.Hit.Id);
            if (asFolder && target is null)
            {
                _list.AddFolder(r.Name, variant.Products);
                _list.Main.Toast($"Added folder “{r.Name}” with {variant.Products.Count} versions");
            }
            else
            {
                // Just the cheapest version
                var cheapest = variant.Products.Where(p => p.FromPrice is not null).OrderBy(p => p.FromPrice).FirstOrDefault() ?? variant.Products.FirstOrDefault();
                if (cheapest is not null) _list.AddPending(cheapest.Id, cheapest.Name, cheapest.ImageUrl, target);
            }
        }
        catch (Exception e)
        {
            _list.Main.Toast(e is GeizhalsException ? e.Message : "Couldn't add the product.");
        }
    }

    [GeneratedRegex(@"geizhals\.[a-z]+/(?:[^/?#]*-)?(a|v)(\d+)\.html", RegexOptions.IgnoreCase)]
    private static partial Regex LinkRegex();
}

public sealed partial class SearchResultViewModel : ViewModelBase
{
    private readonly SearchViewModel _owner;
    public SearchHit Hit { get; }

    [ObservableProperty] private Bitmap? _image;
    [ObservableProperty] private string _name;
    [ObservableProperty] private string? _priceText;
    [ObservableProperty] private string? _detailText;
    [ObservableProperty] private bool _isLoadingPrice;
    [ObservableProperty] private bool _isHighlighted;

    public SearchResultViewModel(SearchHit hit, SearchViewModel owner)
    {
        Hit = hit;
        _owner = owner;
        _name = hit.Name;
        _detailText = hit.Kind == SearchHitKind.Variant ? "All versions" : null;
        _ = LoadImageAsync(hit.ImageUrl);
    }

    public bool IsVariant => Hit.Kind == SearchHitKind.Variant;
    public bool IsLink => Hit.Kind == SearchHitKind.Link;
    public string ShopBadge => IsLink && Uri.TryCreate(Hit.Id, UriKind.Absolute, out var u) ? (u.Host.StartsWith("www.") ? u.Host[4..] : u.Host) : "";
    public bool CanAddAsFolder => IsVariant && !_owner.HasTarget;

    private async Task LoadImageAsync(string? url) => Image = await ImageCache.GetAsync(url);

    public async Task LoadDetailsAsync(CancellationToken ct)
    {
        IsLoadingPrice = true;
        try
        {
            if (Hit.Kind == SearchHitKind.Link)
            {
                var page = SearchViewModel.ProductCache.TryGetValue(Hit.Id, out var cached) ? cached : await LinkImporter.GetAsync(Hit.Id, ct);
                var offer = page.Offers.FirstOrDefault();
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    PriceText = offer is null ? null : Money.Format(offer.Price);
                    DetailText = offer is null
                        ? (page.ImageUrl is null ? "Shop page couldn't be read – adds the link" : "No price on the page")
                        : (offer.Shipping switch { null => "", 0 => "free shipping · ", var s => $"+ {Money.Format(s.Value)} shipping · " }) + offer.Shop;
                });
            }
            else if (Hit.Kind == SearchHitKind.Product)
            {
                var info = SearchViewModel.ProductCache.TryGetValue(Hit.Id, out var c) ? c
                    : await GeizhalsClient.Shared.GetProductAsync(Hit.Id, ct: ct);
                SearchViewModel.ProductCache[Hit.Id] = info;
                var best = info.Cheapest(SettingsService.Current.CheapestIncludesShipping);
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (Name == "Product from link") Name = info.Name;
                    if (Image is null && info.ImageUrl is not null) Image = await ImageCache.GetAsync(info.ImageUrl);
                    PriceText = best is null ? "no offers" : Money.Format(best.Price);
                    DetailText = best is null ? null
                        : (best.Shipping switch { null => "", 0 => "free shipping · ", var s => $"+ {Money.Format(s.Value)} shipping · " }) + best.Shop;
                });
            }
            else
            {
                var info = SearchViewModel.VariantCache.TryGetValue(Hit.Id, out var c) ? c
                    : await GeizhalsClient.Shared.GetVariantAsync(Hit.Id, ct);
                SearchViewModel.VariantCache[Hit.Id] = info;
                var from = info.Products.Select(p => p.FromPrice).Where(p => p is not null).Min();
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (Name == "Product from link") Name = info.Name;
                    PriceText = from is null ? null : "from " + Money.Format(from.Value);
                    DetailText = info.Products.Count == 1 ? "1 version" : $"{info.Products.Count} versions";
                    if (Image is null && info.Products.FirstOrDefault()?.ImageUrl is { } img) _ = LoadImageAsync(img);
                });
            }
        }
        catch (OperationCanceledException) { }
        catch { PriceText = null; }
        finally { IsLoadingPrice = false; }
    }

    [RelayCommand] private Task Add() => _owner.AddAsync(this, asFolder: false);
    [RelayCommand] private Task AddFolder() => _owner.AddAsync(this, asFolder: true);
}
