using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PriceTracker.Models;
using PriceTracker.Services;
using PriceTracker.Wishlists.Models;
using PriceTracker.Wishlists.Services;

namespace PriceTracker.Wishlists.ViewModels;

/// <summary>
/// Price Tracker's detail pane for a wishlist product or folder: price history chart (Geizhals' own history
/// plus the prices recorded at each refresh), new and used price, usual / lowest / highest price and deals.
/// </summary>
public sealed partial class PriceInsightViewModel : ObservableObject
{
    public EntryViewModel Entry { get; }
    private readonly List<ItemEntry> _items;

    public PriceInsightViewModel(EntryViewModel entry)
    {
        Entry = entry;
        var products = entry.IsFolder ? entry.Children.ToList() : [entry];
        _items = products.Select(p => p.AsItem()).ToList();
        Members = entry.IsFolder ? products : [];
        // A folder made from a tracked "all versions" link keeps that link's own history too
        History = entry.IsFolder
            ? MergeHistory(entry.Model.History.Count > 0 ? [.. _items, WishTracking.AsItem(entry.Model)] : _items)
            : DealRules.ItemHistory(_items[0]).Where(p => p.Time >= DateTime.Now.AddYears(-2)).ToList();
    }

    private ItemEntry? Single => Entry.IsFolder ? null : _items[0];

    public string Name => Entry.Name;
    public Bitmap? Image => Entry.PreviewImage;
    public bool IsFolder => Entry.IsFolder;
    public string SubtitleText => IsFolder ? $"Folder · {Entry.FolderCountText}" : CheckedText;
    public bool HasError => !IsFolder && Single!.LastError is not null;

    private string CheckedText => Single!.LastError ?? (Single.LastChecked is null ? "Not checked yet" : $"Checked {Format.Ago(Single.LastChecked)}");

    // ---- deals
    public bool IsDeal => Entry.IsDeal;
    public string? DealBadge => Entry.DealBadge;
    public string DealReasons => Entry.DealReasons;

    // ---- new / used
    private ItemEntry? CheapestNew => _items.Where(i => i.NewPrice.HasValue).OrderBy(i => i.NewPrice).FirstOrDefault();
    private ItemEntry? CheapestUsed => _items.Where(i => i.UsedPrice.HasValue).OrderBy(i => i.UsedPrice).FirstOrDefault();

    public string NewCaption => IsFolder ? "CHEAPEST NEW" : "NEW";
    public string UsedCaption => IsFolder ? "CHEAPEST USED" : "USED / REFURB.";
    public string NewPriceText => Format.Money(CheapestNew?.NewPrice);
    public string NewShopText => CheapestNew is not { } c ? "No offers"
        : IsFolder ? c.Name
        : c.NewShop is { Length: > 0 } shop ? (c.OfferCount > 1 ? $"{shop} · {c.OfferCount} offers" : shop)
        : c.OfferCount > 0 ? $"{c.OfferCount} offers" : "";
    public bool HasUsed => CheapestUsed is not null;
    public string UsedPriceText => Format.Money(CheapestUsed?.UsedPrice);
    public string UsedLabelText => CheapestUsed is not { } u ? "None listed" : IsFolder ? u.Name : u.UsedLabel ?? "Used";
    public bool ShowsEdited => !IsFolder && Entry.IsAdjusted;
    public string EditedText => $"Your price with corrections: {Entry.TotalText}";

    // ---- statistics
    public string UsualCaption => IsFolder ? "PRICE RANGE" : "USUAL";
    public string UsualText => IsFolder
        ? (_items.Count(i => i.NewPrice.HasValue) < 2 ? "—" : $"{Format.Money(_items.Min(i => i.NewPrice))} – {Format.Money(_items.Max(i => i.NewPrice))}")
        : DealRules.UsualPrice(Single!) is { } u ? Format.Money(u) : "collecting…";
    public string LowestText => History.Where(p => p.A.HasValue).Select(p => p.A).DefaultIfEmpty().Min() is { } l ? Format.Money(l) : "—";
    public string HighestText => History.Where(p => p.A.HasValue).Select(p => p.A).DefaultIfEmpty().Max() is { } h ? Format.Money(h) : "—";

    public string TrendText
    {
        get
        {
            var pts = History.Where(p => p.A.HasValue).ToList();
            if (pts.Count < 2) return "";
            var first = pts.First(p => p.Time >= DateTime.Now.AddDays(-30) || p == pts[^1]).A!.Value;
            var now = pts[^1].A!.Value;
            if (first == 0) return "";
            var pct = (double)((now - first) / first) * 100;
            return Math.Abs(pct) < 0.5 ? "stable (30 days)" : $"{(pct < 0 ? "▼" : "▲")} {Math.Abs(pct):0.#}% (30 days)";
        }
    }
    public bool TrendDown => TrendText.StartsWith('▼');
    public bool HasTrend => TrendText.Length > 0;

    // ---- chart
    /// <summary>A = cheapest new price, B = cheapest used price (last two years).</summary>
    public List<PricePoint> History { get; }
    public bool HasChart => History.Count > 0;
    public string ChartTitle => IsFolder ? "PRICE HISTORY · CHEAPEST VERSION" : "PRICE HISTORY";
    public string NewSeriesName => IsFolder ? "Cheapest new" : "New";
    public string UsedSeriesName => IsFolder ? "Cheapest used" : "Used";
    public string HistorySourceText
    {
        get
        {
            var gh = _items.Where(i => i.GeizhalsHistory.Count > 0).Select(i => i.GeizhalsHistory[0].Time).DefaultIfEmpty().Min();
            if (Entry.IsShopLink) return "Recorded by Price Tracker at each refresh";
            if (gh != default) return $"Geizhals price history since {gh:MMM yyyy} + recorded by Price Tracker (last 2 years shown)";
            return _items.Any(i => i.GeizhalsHistoryFetched is null && i.Url.Length > 0)
                ? "Recorded by Price Tracker at each refresh – Geizhals' own history loads in the background"
                : "Recorded by Price Tracker at each refresh";
        }
    }

    // ---- folder versions
    public IReadOnlyList<EntryViewModel> Members { get; }
    public bool HasMembers => Members.Count > 0;

    // ---- links
    public bool IsGeizhals => !Entry.IsShopLink && (Single?.Url is { Length: > 0 } || IsFolder);
    public bool IsShopLink => Entry.IsShopLink;

    [RelayCommand] private void OpenGeizhals() => Links.Open(IsFolder ? CheapestNew?.Url : Single!.Url);
    [RelayCommand] private void OpenOffers() => Links.Open((IsFolder ? CheapestNew?.Url : Single!.Url)?.Split('#')[0] + "#offerlist");
    [RelayCommand] private void OpenUsed() => Links.Open(CheapestUsed?.UsedUrl ?? CheapestUsed?.Url);
    [RelayCommand] private void OpenShop() => Entry.OpenShopCommand.Execute(null);
    [RelayCommand] private void Select(EntryViewModel member) => Entry.Owner.Main.ShowDetails(member);
    [RelayCommand] private void Close() => Entry.Owner.Main.Details = null;

    /// <summary>Cheapest new / used price across all versions over time.</summary>
    private static List<PricePoint> MergeHistory(List<ItemEntry> items)
    {
        var hist = items.Select(i => DealRules.ItemHistory(i).Where(p => p.Time >= DateTime.Now.AddYears(-2)).ToList()).ToList();
        var times = hist.SelectMany(h => h.Select(p => p.Time)).Distinct().OrderBy(t => t).ToList();
        var result = new List<PricePoint>();
        foreach (var t in times)
        {
            decimal? Min(Func<PricePoint, decimal?> sel) => hist
                .Select(h => h.LastOrDefault(p => p.Time <= t && sel(p).HasValue))
                .Where(p => p != null).Select(p => sel(p!)).Min();
            var point = new PricePoint { Time = t, A = Min(p => p.A), B = Min(p => p.B) };
            if (result.Count > 0 && result[^1].A == point.A && result[^1].B == point.B) continue;
            result.Add(point);
        }
        return result;
    }
}
