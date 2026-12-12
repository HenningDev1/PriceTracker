using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PriceTracker.Wishlists.Models;
using PriceTracker.Services;
using PriceTracker.Wishlists.Services;

namespace PriceTracker.Wishlists.ViewModels;

public sealed partial class WishlistsViewModel : ViewModelBase, IWishlistSource
{
    public ObservableCollection<WishlistViewModel> Lists { get; } = [];

    [ObservableProperty] private ViewModelBase? _currentPage;
    [ObservableProperty] private ViewModelBase? _overlay;
    [ObservableProperty] private string? _toastText;
    [ObservableProperty] private bool _isRefreshingAll;

    /// <summary>Set by the window: focuses the add-product box.</summary>
    public Action? FocusSearch { get; set; }

    /// <summary>Set by the window: asks for a file to save to. (title, suggested file name, extension) → path.</summary>
    public Func<string, string, string, Task<string?>>? PickSaveFile { get; set; }
    public Func<string, Task<string?>>? PickOpenFile { get; set; }

    private DispatcherTimer? _toastTimer;

    public WishlistsViewModel()
    {
        foreach (var l in WishlistStore.Book.Lists) Lists.Add(new WishlistViewModel(l, this));
        var last = Lists.FirstOrDefault(l => l.Model.Id == SettingsService.Current.LastListId) ?? Lists.FirstOrDefault();
        if (last is not null) Select(last);
        ThemeService.Changed += () =>
        {
            foreach (var l in Lists) l.RaiseDecor();
        };
    }

    public WishlistViewModel? CurrentList => CurrentPage as WishlistViewModel;

    partial void OnCurrentPageChanged(ViewModelBase? value)
    {
        foreach (var l in Lists) l.IsSelected = l == value;
        Details = null;
        OnPropertyChanged(nameof(CurrentList));
        if (value is WishlistViewModel w)
        {
            SettingsService.Current.LastListId = w.Model.Id;
            TrySaveSettings();
        }
    }

    [RelayCommand] public void Select(WishlistViewModel list) => CurrentPage = list;

    // ------------------------------------------------------------------ lists

    [RelayCommand]
    private void NewList()
    {
        Prompt("New wishlist", "Birthday, Christmas, new PC build…", "", "Create", name =>
        {
            var cover = Decor.Covers[Lists.Count % Decor.Covers.Count].Name;
            var icon = Decor.Icons[(Lists.Count * 3 + 1) % Decor.Icons.Count].Name;
            var model = new Wishlist { Name = name, Decor = new WishlistDecor { Cover = cover, Icon = icon } };
            WishlistStore.Book.Lists.Add(model);
            var vm = new WishlistViewModel(model, this);
            Lists.Add(vm);
            Select(vm);
            WishlistStore.SaveSoon();
        });
    }

    [RelayCommand]
    private void DeleteList(WishlistViewModel list)
    {
        Confirm($"Delete “{list.Name}”?", "The wishlist and everything on it will be deleted. This can't be undone.", "Delete", true, () =>
        {
            var i = Lists.IndexOf(list);
            Lists.Remove(list);
            WishlistStore.Book.Lists.Remove(list.Model);
            if (Lists.Count == 0)
            {
                var model = new Wishlist();
                WishlistStore.Book.Lists.Add(model);
                Lists.Add(new WishlistViewModel(model, this));
            }
            if (CurrentPage == list) Select(Lists[Math.Clamp(i, 0, Lists.Count - 1)]);
            WishlistStore.SaveSoon();
        });
    }

    [RelayCommand]
    private void DuplicateList(WishlistViewModel list)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(list.Model, WishStorage.Json);
        var copy = System.Text.Json.JsonSerializer.Deserialize<Wishlist>(json, WishStorage.Json)!;
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name = list.Name + " copy";
        WishlistStore.Book.Lists.Insert(Lists.IndexOf(list) + 1, copy);
        var vm = new WishlistViewModel(copy, this);
        Lists.Insert(Lists.IndexOf(list) + 1, vm);
        Select(vm);
        WishlistStore.SaveSoon();
    }

    [RelayCommand]
    private void RenameList(WishlistViewModel list) => Prompt("Rename wishlist", null, list.Name, "Rename", n => list.Name = n);

    [RelayCommand]
    private void Decorate(WishlistViewModel? list)
    {
        list ??= CurrentList;
        if (list is not null) Overlay = new DecorateViewModel(list, this);
    }

    [RelayCommand]
    private void Export(WishlistViewModel? list)
    {
        list ??= CurrentList;
        if (list is not null) Overlay = new ExportViewModel(list, this);
    }

    [RelayCommand]
    private async Task Import()
    {
        if (PickOpenFile is null) return;
        var path = await PickOpenFile("Import a Wishlist file");
        if (path is null) return;
        try
        {
            var lists = ExportService.Import(path);
            foreach (var l in lists)
            {
                WishlistStore.Book.Lists.Add(l);
                var vm = new WishlistViewModel(l, this);
                Lists.Add(vm);
                Select(vm);
                _ = vm.RefreshAsync();
            }
            WishlistStore.SaveSoon();
            Toast(lists.Count == 1 ? $"Imported “{lists[0].Name}”" : $"Imported {lists.Count} wishlists");
        }
        catch (Exception e)
        {
            Toast("Import failed: " + e.Message);
        }
    }

    // ------------------------------------------------------------------ prices

    /// <summary>Refreshes every product on every list (the refresh button; Ctrl+R / F5).</summary>
    [RelayCommand] private Task RefreshAll() => RefreshAllAsync();

    /// <summary>Refreshes every product on every list; returns how many prices couldn't be loaded.</summary>
    public async Task<int> RefreshAllAsync(bool quiet = false)
    {
        if (IsRefreshingAll) return 0;
        IsRefreshingAll = true;
        try
        {
            // Current list first, so what's on screen updates first
            var ordered = Lists.OrderBy(l => l == CurrentList ? 0 : 1).ToList();
            foreach (var l in ordered) l.IsRefreshing = true;
            await Task.WhenAll(ordered.Select(async l =>
            {
                try { await Task.WhenAll(l.Entries.ToList().Select(e => e.RefreshAsync())); }
                finally { l.IsRefreshing = false; l.RaiseTotals(); }
            }));
            var failed = Lists.SelectMany(l => l.AllProducts).Count(p => p.Error is not null && p.Model.Price is null);
            if (!quiet) Toast(failed == 0 ? "Prices are up to date" : $"Prices updated – {failed} couldn't be loaded");
            WishlistStore.SaveSoon();
            ReloadDetails();
            PricesChanged?.Invoke();
            return failed;
        }
        finally { IsRefreshingAll = false; }
    }

    // ------------------------------------------------------------------ Price Tracker integration

    /// <summary>Raised after prices, used offers or histories changed (the deal list listens).</summary>
    public event Action? PricesChanged;

    public void RaisePricesChanged() => PricesChanged?.Invoke();

    bool IWishlistSource.HasProducts => Lists.Any(l => l.AllProducts.Any(p => p.Model.GeizhalsId is not null || p.IsShopLink));

    Task<int> IWishlistSource.RefreshAllAsync(bool quiet) => RefreshAllAsync(quiet);

    public async Task<int> BackfillHistoryAsync()
    {
        int n = 0;
        foreach (var p in Lists.SelectMany(l => l.AllProducts).Where(p => p.HistoryDue && p.Model.GeizhalsHistoryFetched is null).ToList())
            if (await p.LoadHistoryAsync()) n++;
        if (n > 0)
        {
            WishlistStore.SaveSoon();
            ReloadDetails();
            PricesChanged?.Invoke();
        }
        return n;
    }

    /// <summary>The price history pane on the right (chart, used offers, usual / lowest / highest price).</summary>
    [ObservableProperty] private PriceInsightViewModel? _details;

    public void ShowDetails(EntryViewModel entry)
    {
        Details = Details?.Entry == entry ? null : new PriceInsightViewModel(entry);
        if (Details is not null) _ = LoadDetailsHistoryAsync(entry);
    }

    private async Task LoadDetailsHistoryAsync(EntryViewModel entry)
    {
        var due = (entry.IsFolder ? entry.Children : [entry]).Where(c => c.HistoryDue && c.Model.GeizhalsHistoryFetched is null).ToList();
        bool any = false;
        foreach (var c in due) any |= await c.LoadHistoryAsync();
        if (any && Details?.Entry == entry) ReloadDetails();
    }

    [RelayCommand] private void CloseDetails() => Details = null;

    /// <summary>Folders made from a Geizhals variant page whose versions weren't loaded yet (old Price Tracker items).</summary>
    public async Task FillVariantFoldersAsync()
    {
        foreach (var list in Lists.ToList())
            foreach (var folder in list.Entries.Where(e => e.IsFolder && e.Model.VariantId is not null).ToList())
            {
                try
                {
                    var variant = await GeizhalsClient.Shared.GetVariantAsync(folder.Model.VariantId!);
                    var have = folder.Children.Select(c => c.Model.GeizhalsId).ToHashSet();
                    foreach (var p in variant.Products.Where(p => have.Add(p.Id))) list.AddPending(p.Id, p.Name, p.ImageUrl, folder);
                    folder.Model.VariantId = null;
                    list.Changed();
                }
                catch { /* tried again next start */ }
            }
    }

    /// <summary>Rebuilds the details pane after new prices came in.</summary>
    public void ReloadDetails()
    {
        if (Details is { } d) Details = new PriceInsightViewModel(d.Entry);
    }

    // ------------------------------------------------------------------ dialogs & toasts

    public void Confirm(string title, string message, string confirmText, bool destructive, Action onConfirm)
        => Overlay = new ConfirmViewModel(this, title, message, confirmText, destructive, onConfirm);

    public void Prompt(string title, string? message, string text, string confirmText, Action<string> onConfirm, bool allowEmpty = false)
        => Overlay = new PromptViewModel(this, title, message, text, confirmText, onConfirm, allowEmpty);

    public void CloseOverlay() => Overlay = null;

    public void Toast(string text)
    {
        ToastText = text;
        _toastTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
        _toastTimer.Tick -= HideToast;
        _toastTimer.Tick += HideToast;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void HideToast(object? sender, EventArgs e)
    {
        _toastTimer?.Stop();
        ToastText = null;
    }

    internal static void TrySaveSettings()
    {
        try { SettingsService.Save(); } catch { /* ignore */ }
    }
}

public sealed partial class ConfirmViewModel(WishlistsViewModel main, string title, string message, string confirmText, bool destructive, Action onConfirm) : ViewModelBase
{
    public string Title => title;
    public string Message => message;
    public string ConfirmText => confirmText;
    public bool IsDestructive => destructive;

    [RelayCommand] private void Cancel() => main.CloseOverlay();

    [RelayCommand]
    private void Ok()
    {
        main.CloseOverlay();
        onConfirm();
    }
}

public sealed partial class PromptViewModel(WishlistsViewModel main, string title, string? message, string text, string confirmText, Action<string> onConfirm, bool allowEmpty) : ViewModelBase
{
    public string Title => title;
    public string? Message => message;
    public bool HasMessage => !string.IsNullOrEmpty(message);
    public string ConfirmText => confirmText;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OkCommand))]
    private string _text = text;

    [RelayCommand] private void Cancel() => main.CloseOverlay();

    private bool CanOk() => allowEmpty || !string.IsNullOrWhiteSpace(Text);

    [RelayCommand(CanExecute = nameof(CanOk))]
    private void Ok()
    {
        main.CloseOverlay();
        onConfirm(Text.Trim());
    }
}
