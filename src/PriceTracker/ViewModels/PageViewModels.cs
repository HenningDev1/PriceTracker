using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PriceTracker.Services;
using PriceTracker.Wishlists.Services;
using PriceTracker.Wishlists.ViewModels;

namespace PriceTracker.ViewModels;

public abstract partial class PageViewModel : ObservableObject
{
    protected readonly Tracker Tracker;
    protected PageViewModel(Tracker tracker) => Tracker = tracker;
    public abstract string Title { get; }
    public abstract void Reload();
}

// ───────────────────────────── Games ─────────────────────────────

public sealed partial class SteamHitViewModel : ObservableObject
{
    public SteamSearchHit Hit { get; }
    [ObservableProperty] private Bitmap? _image;
    public SteamHitViewModel(SteamSearchHit hit) { Hit = hit; _ = Load(); }
    private async Task Load() => Image = await ImageLoader.GetAsync(Hit.Image, 240);
    public string Name => Hit.Name;
    public string PriceText => Hit.Price.HasValue ? Format.Money(Hit.Price) : "";
}

public sealed partial class GamesPageViewModel : PageViewModel
{
    public override string Title => "Games";
    public ObservableCollection<GameViewModel> Games { get; } = new();
    public ObservableCollection<SteamHitViewModel> SearchResults { get; } = new();
    public string[] SortOptions { get; } = { "Best deal", "Name", "Price", "Discount", "Key savings", "Recently added" };

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private string _sort = "Best deal";
    [ObservableProperty] private GameViewModel? _selected;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _isSearchOpen;
    [ObservableProperty] private bool _isSearching;
    [ObservableProperty] private string _subtitle = "";

    public bool HasProfile => !string.IsNullOrWhiteSpace(Tracker.Settings.SteamProfile);
    public bool IsEmpty => Games.Count == 0 && string.IsNullOrEmpty(Filter);

    public GamesPageViewModel(Tracker tracker) : base(tracker) { }

    partial void OnFilterChanged(string value) => Reload();
    partial void OnSortChanged(string value) => Reload();

    public override void Reload()
    {
        var keep = Selected?.AppId;
        var all = Tracker.Data.Games.Select(g => new GameViewModel(g, Tracker));
        if (!string.IsNullOrWhiteSpace(Filter))
            all = all.Where(g => g.Name.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase));
        all = Sort switch
        {
            "Name" => all.OrderBy(g => g.Name),
            "Price" => all.OrderBy(g => g.BestPrice ?? decimal.MaxValue),
            "Discount" => all.OrderByDescending(g => g.Entry.Discount).ThenBy(g => g.Name),
            "Key savings" => all.OrderByDescending(g => (g.Entry.SteamPrice ?? 0) - (g.Entry.KeyPrice ?? g.Entry.SteamPrice ?? 0)),
            "Recently added" => all.OrderByDescending(g => g.Entry.Added),
            _ => all.OrderByDescending(g => g.Deals.Select(d => d.Score).DefaultIfEmpty(0).Max()).ThenByDescending(g => g.Entry.Discount).ThenBy(g => g.Name),
        };
        Games.Clear();
        foreach (var g in all) Games.Add(g);
        Selected = Games.FirstOrDefault(g => g.AppId == keep) ?? Games.FirstOrDefault();

        var total = Tracker.Data.Games.Count;
        var onSale = Tracker.Data.Games.Count(g => g.Discount > 0);
        Subtitle = total == 0 ? "Import your Steam wishlist or add games manually"
            : $"{total} game{(total == 1 ? "" : "s")} · {onSale} on sale";
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasProfile));
    }

    [RelayCommand] private Task ImportWishlist() => Tracker.SyncWishlistAsync();
    [RelayCommand] private Task Refresh() => Tracker.RefreshGamesAsync();

    [RelayCommand] private void ToggleSearch() => IsSearchOpen = !IsSearchOpen;
    [RelayCommand] private void GoToSettings() => App.Main?.Navigate("Settings");

    [RelayCommand]
    private async Task Search()
    {
        if (string.IsNullOrWhiteSpace(SearchText)) return;
        IsSearching = true;
        try
        {
            var hits = await SteamService.SearchAsync(SearchText.Trim(), Tracker.Settings.Country);
            SearchResults.Clear();
            foreach (var h in hits) SearchResults.Add(new SteamHitViewModel(h));
        }
        catch (Exception ex) { App.Main?.SetStatus("Steam search failed: " + ex.Message); }
        finally { IsSearching = false; }
    }

    [RelayCommand]
    private async Task Add(SteamHitViewModel hit)
    {
        IsSearchOpen = false;
        SearchResults.Clear();
        SearchText = "";
        await Tracker.AddGameAsync(hit.Hit.AppId, hit.Hit.Name);
    }
}

// ───────────────────────────── Wishlists ─────────────────────────────

/// The Wishlist page: every wishlist with live prices, price history, used offers and deals.
public sealed class WishlistsPageViewModel : PageViewModel
{
    public override string Title => "Wishlists";
    public WishlistsViewModel Hub { get; }
    public WishlistsPageViewModel(Tracker tracker, WishlistsViewModel hub) : base(tracker) => Hub = hub;
    public override void Reload() { }
}

// ───────────────────────────── Deals ─────────────────────────────

public sealed class DealLink(string label, string url)
{
    public string Label { get; } = label;
    public string Url { get; } = url;
    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => Links.Open(url));
}

public sealed partial class DealViewModel : ObservableObject
{
    [ObservableProperty] private Bitmap? _image;
    public required string Name { get; init; }
    public required string Badge { get; init; }
    public required string Reason { get; init; }
    public required string PriceText { get; init; }
    public string? OldPriceText { get; init; }
    public required string Kind { get; init; }       // "Game" | "Item"
    /// <summary>Shop buttons, cheapest first; the first one is drawn as the main button.</summary>
    public required IReadOnlyList<DealLink> Links { get; init; }
    public DealLink? MainLink => Links.FirstOrDefault();
    public IEnumerable<DealLink> MoreLinks => Links.Skip(1);
    public bool HasOldPrice => OldPriceText != null;
    public bool IsAllTimeLow { get; init; }
    public double Score { get; init; }
    public bool Wide { get; init; }

    // Side-by-side comparison of the two ways to buy (games: Steam vs. key; items: new vs. used)
    public string? ALabel { get; init; }
    public string? APrice { get; init; }
    public string? BLabel { get; init; }
    public string? BPrice { get; init; }
    public bool ACheaper { get; init; }
    public bool BCheaper { get; init; }
    public bool HasCompare => APrice != null && BPrice != null;
    /// <summary>"with a key" / "on Steam" – where the big price comes from.</summary>
    public string? PriceSource { get; init; }
    public bool HasPriceSource => PriceSource != null;

    /// <summary>Opens the game or item with its full details and price history.</summary>
    public Action? ShowDetails { get; init; }

    public async Task LoadAsync(string? url, int width) => Image = await ImageLoader.GetAsync(url, width);

    [RelayCommand] private void OpenDetails() => ShowDetails?.Invoke();
}

public sealed partial class DealsPageViewModel : PageViewModel
{
    public override string Title => "Deals";
    public ObservableCollection<DealViewModel> Deals { get; } = new();
    public string[] Filters { get; } = { "All", "Games", "Items" };
    [ObservableProperty] private string _filter = "All";
    [ObservableProperty] private string _subtitle = "";
    [ObservableProperty] private int _count;

    public string RulesText =>
        $"Games: all-time low on Steam (needs GG.deals/IsThereAnyDeal or {DealRules.OwnHistoryDays} days of history), Steam discount ≥ {Tracker.Settings.GameDealDiscount}%, or a key ≥ {Tracker.Settings.KeyDealPercent}% under Steam's regular price.\n" +
        $"Items: new price ≥ {Tracker.Settings.ItemDealPercent}% under its usual (90-day median) price, a new all-time low, or a used offer ≥ {DealRules.UsedBargainPercent}% under new.";

    public bool IsEmpty => Deals.Count == 0;

    public DealsPageViewModel(Tracker tracker) : base(tracker) { }

    partial void OnFilterChanged(string value) => Reload();

    public override void Reload()
    {
        var list = new List<DealViewModel>();
        var s = Tracker.Settings;
        foreach (var g in Tracker.Data.Games)
        {
            var deals = DealRules.ForGame(g, s);
            if (deals.Count == 0) continue;
            var top = deals.OrderByDescending(d => d.Score).First();
            // Always buy where it's cheapest: a key is usually cheaper even when the deal is Steam's sale
            bool keyCheaper = g.KeyPrice is { } kp && (g.SteamPrice is not { } sp0 || kp < sp0);
            var steamUrl = SteamService.StoreUrl(g.AppId);
            var keysUrl = g.KeySource == "GG.deals" && g.GgDealsUrl != null ? g.GgDealsUrl
                : g.KeyPageUrl ?? $"https://www.keyforsteam.de/?s={Uri.EscapeDataString(g.Name)}";
            var steamLink = new DealLink("Steam", steamUrl);
            var keyLink = g.KeyPrice.HasValue ? new DealLink("View keys", keysUrl) : null;
            var links = new List<DealLink>();
            if (keyCheaper) { links.Add(keyLink!); links.Add(steamLink); }
            else { links.Add(steamLink); if (keyLink != null) links.Add(keyLink); }
            links.Add(new DealLink("SteamDB", SteamService.SteamDbUrl(g.AppId)));
            var best = keyCheaper ? g.KeyPrice : g.SteamPrice;
            var appId = g.AppId;
            var vm = new DealViewModel
            {
                Name = g.Name,
                Badge = top.Badge,
                Reason = string.Join("\n", deals.Select(d => d.Reason)),
                PriceText = Format.Money(best),
                OldPriceText = g.SteamRegular is { } reg && reg > (best ?? 0) ? Format.Money(reg) : null,
                PriceSource = g.KeyPrice.HasValue ? keyCheaper ? "with a key" : "on Steam" : null,
                Kind = "Game",
                Links = links,
                ALabel = "STEAM",
                APrice = g.SteamPrice is { } sp ? Format.Money(sp) + (g.Discount > 0 ? $"  −{g.Discount}%" : "") : null,
                BLabel = "BEST KEY",
                BPrice = g.KeyPrice is { } k ? Format.Money(k) : null,
                ACheaper = !keyCheaper,
                BCheaper = keyCheaper,
                IsAllTimeLow = deals.Any(d => d.Kind == DealKind.AllTimeLow) || deals.Any(d => d.Badge.Contains("all-time", StringComparison.OrdinalIgnoreCase)),
                Score = top.Score,
                Wide = true,
                ShowDetails = () => App.Main?.ShowGame(appId),
            };
            _ = vm.LoadAsync(g.CoverUrl, 460);
            list.Add(vm);
        }
        foreach (var e in WishlistStore.AllProducts().Where(e => e.GeizhalsId != null || e.IsShopLink))
        {
            var i = WishTracking.AsItem(e);
            var deals = DealRules.ForItem(i, s);
            if (deals.Count == 0) continue;
            var top = deals.OrderByDescending(d => d.Score).First();
            bool used = top.Kind == DealKind.UsedBargain;
            var page = string.IsNullOrEmpty(i.Url) ? e.Price?.ShopUrl ?? "" : i.Url;
            var links = new List<DealLink>();
            if (used && i.UsedUrl is { Length: > 0 } usedUrl) links.Add(new DealLink("Used offer", usedUrl));
            if (e.Price?.ShopUrl is { Length: > 0 } shop && !e.IsShopLink) links.Add(new DealLink("Cheapest shop", shop));
            if (page.Length > 0) links.Add(new DealLink(e.IsShopLink ? "Shop" : "Geizhals", page));
            if (!used && i.UsedUrl is { Length: > 0 } usedLink) links.Add(new DealLink("Used offer", usedLink));
            var entry = e;
            var vm = new DealViewModel
            {
                Name = i.Name,
                Badge = top.Badge,
                Reason = string.Join('\n', deals.Select(d => d.Reason)),
                PriceText = Format.Money(used ? i.UsedPrice : i.NewPrice),
                OldPriceText = used ? Format.Money(i.NewPrice) : DealRules.UsualPrice(i) is { } u ? Format.Money(u) : null,
                PriceSource = i.UsedPrice.HasValue ? used ? "used" : "new" : null,
                Kind = "Item",
                Links = links,
                ALabel = "NEW",
                APrice = i.NewPrice is { } np ? Format.Money(np) : null,
                BLabel = "USED",
                BPrice = i.UsedPrice is { } up ? Format.Money(up) : null,
                ACheaper = i.NewPrice is { } n1 && (i.UsedPrice is not { } u1 || n1 <= u1),
                BCheaper = i.UsedPrice is { } u2 && (i.NewPrice is not { } n2 || u2 < n2),
                IsAllTimeLow = top.Kind == DealKind.AllTimeLow,
                Score = top.Score,
                ShowDetails = () => App.Main?.ShowWishlistItem(entry),
            };
            _ = vm.LoadAsync(i.ImageUrl, 300);
            list.Add(vm);
        }

        Count = list.Count;
        if (Filter == "Games") list = list.Where(d => d.Kind == "Game").ToList();
        if (Filter == "Items") list = list.Where(d => d.Kind == "Item").ToList();

        Deals.Clear();
        foreach (var d in list.OrderByDescending(d => d.IsAllTimeLow).ThenByDescending(d => d.Score)) Deals.Add(d);
        Subtitle = Count == 0 ? "Nothing unusually cheap right now" : $"{Count} deal{(Count == 1 ? "" : "s")} right now";
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(RulesText));
    }
}
