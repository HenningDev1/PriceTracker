using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PriceTracker.Services;
using PriceTracker.Wishlists.Models;
using PriceTracker.Wishlists.Services;

namespace PriceTracker.Wishlists.ViewModels;

/// <summary>One wishlist: its entries, decoration, totals and the add-product search.</summary>
public sealed partial class WishlistViewModel : ViewModelBase
{
    public Wishlist Model { get; }
    public WishlistsViewModel Main { get; }
    public ObservableCollection<EntryViewModel> Entries { get; } = [];
    public SearchViewModel Search { get; }

    [ObservableProperty] private bool _isSelected;

    public WishlistViewModel(Wishlist model, WishlistsViewModel main)
    {
        Model = model;
        Main = main;
        foreach (var e in model.Entries) Entries.Add(new EntryViewModel(e, this));
        Search = new SearchViewModel(this);
        Entries.CollectionChanged += (_, _) => { RaiseTotals(); RaiseRanks(); OnPropertyChanged(nameof(IsEmpty)); };
    }

    // ------------------------------------------------------------------ basics

    public string Name
    {
        get => Model.Name;
        set
        {
            if (Model.Name == value) return;
            Model.Name = value;
            OnPropertyChanged();
            Changed(structural: false);
        }
    }

    public string Description
    {
        get => Model.Description;
        set
        {
            if (Model.Description == value) return;
            Model.Description = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasDescription));
            Changed(structural: false);
        }
    }

    public bool HasDescription => !string.IsNullOrWhiteSpace(Model.Description);
    public bool IsEmpty => Entries.Count == 0;

    /// <summary>All products, including those inside folders.</summary>
    public IEnumerable<EntryViewModel> AllProducts => Entries.SelectMany(e => e.IsFolder ? e.Children.AsEnumerable() : [e]);

    // ------------------------------------------------------------------ decoration

    public WishlistDecor Decor => Model.Decor;
    public CoverOption Cover => Services.Decor.Cover(Decor.Cover);
    public IconOption Icon => Services.Decor.IconFor(Decor.Icon);
    public TitleStyleOption TitleStyle => Services.Decor.TitleStyle(Decor.TitleStyle);
    public FontFamily TitleFont => TitleStyle.Family ?? ThemeService.CurrentFont();
    public FontWeight TitleWeight => TitleStyle.Weight;
    public string Pattern => Decor.Pattern;
    public bool IsGrid => Decor.Layout == "Grid";
    public bool IsList => !IsGrid;
    public bool ShowImages => Decor.ShowImages;
    public bool ShowShipping => Decor.ShowShipping;
    public bool ShowNotes => Decor.ShowNotes;
    public bool IsRanked => Decor.Ranked;
    public IBrush CardBrush => Decor.TintedCards ? Cover.SoftBrush : Avalonia.Media.Brushes.Transparent;

    /// <summary>Called by the decorate sheet after any change.</summary>
    public void RaiseDecor()
    {
        foreach (var name in new[] { nameof(Decor), nameof(Cover), nameof(Icon), nameof(TitleStyle), nameof(TitleFont), nameof(TitleWeight),
                     nameof(Pattern), nameof(IsGrid), nameof(IsList), nameof(ShowImages), nameof(ShowShipping), nameof(ShowNotes), nameof(CardBrush), nameof(IsRanked) })
            OnPropertyChanged(name);
        foreach (var e in Entries) e.RaiseDecor();
        RaiseRanks();
        Changed(structural: false);
    }

    // ------------------------------------------------------------------ ranking

    [RelayCommand]
    private void ToggleRanking()
    {
        Decor.Ranked = !Decor.Ranked;
        RaiseDecor();
        Main.Toast(Decor.Ranked ? "Ranking on – drag the numbers to reorder" : "Ranking off");
    }

    public void RaiseRanks()
    {
        foreach (var e in Entries) e.RaiseRank();
    }

    /// <summary>Moves a top-level entry to a new position (drag to rank).</summary>
    public void MoveTo(EntryViewModel e, int index)
    {
        var list = e.Parent?.Children ?? Entries;
        var from = list.IndexOf(e);
        index = Math.Clamp(index, 0, list.Count - 1);
        if (from < 0 || from == index) return;
        list.Move(from, index);
        Changed();
    }

    // ------------------------------------------------------------------ totals

    public int ProductCount => AllProducts.Count();

    /// <summary>Sum of what's on the list: each product, and for each folder its cheapest version.</summary>
    public decimal Total => Entries.Select(e => e.EffectivePrice).OfType<PriceSnapshot>()
        .Sum(p => SettingsService.Current.CheapestIncludesShipping ? p.Total : p.Price);

    public string TotalText => Money.Format(Total);
    public string Summary
    {
        get
        {
            var n = Entries.Count;
            var items = n == 1 ? "1 item" : $"{n} items";
            return n == 0 ? "Empty" : $"{items} · {TotalText}";
        }
    }

    public string UpdatedText
    {
        get
        {
            var last = AllProducts.Select(p => p.Model.Price?.Updated).Max();
            if (last is null) return "Prices not loaded yet";
            var ago = DateTime.Now - last.Value;
            return ago.TotalMinutes < 1 ? "Prices updated just now"
                : ago.TotalHours < 1 ? $"Prices updated {(int)ago.TotalMinutes} min ago"
                : ago.TotalDays < 1 ? $"Prices updated {(int)ago.TotalHours} h ago"
                : $"Prices from {last:dd.MM.yyyy}";
        }
    }

    public void RaiseTotals()
    {
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(TotalText));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(ProductCount));
        OnPropertyChanged(nameof(UpdatedText));
    }

    /// <summary>Marks the list dirty: writes the model and refreshes totals.</summary>
    public void Changed(bool structural = true)
    {
        if (structural) SyncModel();
        RaiseTotals();
        WishlistStore.SaveSoon();
    }

    /// <summary>Copies the order of view models back into the model lists.</summary>
    private void SyncModel()
    {
        Model.Entries = Entries.Select(e => e.Model).ToList();
        foreach (var f in Entries.Where(e => e.IsFolder))
            f.Model.Children = f.Children.Select(c => c.Model).ToList();
    }

    // ------------------------------------------------------------------ refresh

    [ObservableProperty] private bool _isRefreshing;

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (IsRefreshing) return;
        IsRefreshing = true;
        try
        {
            await Task.WhenAll(Entries.ToList().Select(e => e.RefreshAsync()));
            RaiseTotals();
            WishlistStore.SaveSoon();
        }
        finally { IsRefreshing = false; }
    }

    // ------------------------------------------------------------------ adding

    public EntryViewModel AddProduct(ProductInfo info, EntryViewModel? folder)
    {
        var model = new WishEntry
        {
            Kind = EntryKind.Product,
            Name = info.Name,
            GeizhalsId = info.IsShopLink ? null : info.Id,
            ProductUrl = info.Url,
            ImageUrl = info.ImageUrl,
        };
        var vm = new EntryViewModel(model, this, folder);
        vm.Apply(info);
        Insert(vm, folder);
        Main.Toast(folder is null ? $"Added “{Short(info.Name)}”" : $"Added to {folder.Name}");
        return vm;
    }

    /// <summary>Adds a product we only know the id/name of yet; the price loads in the background.</summary>
    public EntryViewModel AddPending(string id, string name, string? imageUrl, EntryViewModel? folder)
    {
        var model = new WishEntry { Kind = EntryKind.Product, Name = name, GeizhalsId = id, ImageUrl = imageUrl };
        var vm = new EntryViewModel(model, this, folder);
        Insert(vm, folder);
        _ = vm.RefreshAsync();
        return vm;
    }

    public EntryViewModel AddFolder(string name, IEnumerable<VariantProduct>? products = null)
    {
        var folder = new EntryViewModel(new WishEntry { Kind = EntryKind.Folder, Name = name, IsExpanded = true }, this);
        Entries.Insert(0, folder);
        if (products is not null)
            foreach (var p in products) AddPending(p.Id, p.Name, p.ImageUrl, folder);
        Changed();
        return folder;
    }

    private void Insert(EntryViewModel vm, EntryViewModel? folder)
    {
        if (folder is not null)
        {
            vm.Parent = folder;
            folder.Children.Add(vm);
            folder.IsExpanded = true;
        }
        else Entries.Insert(0, vm);
        Changed();
    }

    private static string Short(string s) => s.Length > 40 ? s[..38] + "…" : s;

    // ------------------------------------------------------------------ entry actions

    public void OpenShop(EntryViewModel e)
    {
        var url = e.EffectivePrice?.ShopUrl;
        if (string.IsNullOrEmpty(url)) url = e.IsFolder ? e.CheapestChild?.Url : e.Url;
        OpenUrl(url);
    }

    public void OpenGeizhals(EntryViewModel e)
    {
        var item = e.IsFolder ? e.CheapestChild : e;
        if (item is null) return;
        // Items from other shops: look the product up on Geizhals instead
        if (item.IsShopLink) { OpenUrl($"{GeizhalsClient.BaseUrl}/?fs={Uri.EscapeDataString(item.Name)}"); return; }
        OpenUrl(item.Url ?? (item.Model.GeizhalsId is { } id ? GeizhalsClient.ProductUrlFor(id) : null));
    }

    public static void OpenUrl(string? url)
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { /* no browser */ }
    }

    public void Remove(EntryViewModel e)
    {
        void Do()
        {
            if (e.Parent is { } f) f.Children.Remove(e);
            else Entries.Remove(e);
            if (Search.Target == e) Search.Target = null;
            Changed();
        }
        if (e.IsFolder && e.Children.Count > 0)
            Main.Confirm($"Delete “{e.Name}”?", $"The folder and its {e.FolderCountText} will be removed from the list.", "Delete", true, Do);
        else Do();
    }

    public void MoveToFolder(EntryViewModel item, EntryViewModel folder)
    {
        if (item.Parent is { } old) old.Children.Remove(item);
        else Entries.Remove(item);
        item.Parent = folder;
        folder.Children.Add(item);
        folder.IsExpanded = true;
        Changed();
    }

    public void MoveOutOfFolder(EntryViewModel item)
    {
        if (item.Parent is not { } folder) return;
        folder.Children.Remove(item);
        item.Parent = null;
        Entries.Insert(Math.Max(0, Entries.IndexOf(folder) + 1), item);
        Changed();
    }

    public void NewFolderWith(EntryViewModel item)
    {
        Main.Prompt("New folder", "Group versions of the same product, e.g. every RTX 5070 you'd consider.", FolderNameFor(item.Name), "Create", name =>
        {
            var index = item.Parent is null ? Entries.IndexOf(item) : -1;
            var folder = AddFolder(name);
            if (index >= 0) { Entries.Remove(folder); Entries.Insert(index, folder); }
            MoveToFolder(item, folder);
        });
    }

    [RelayCommand]
    private void NewFolder()
        => Main.Prompt("New folder", "Group versions of the same product, e.g. every RTX 5070 you'd consider.", "", "Create", name => AddFolder(name));

    public void Ungroup(EntryViewModel folder)
    {
        var index = Entries.IndexOf(folder);
        foreach (var c in folder.Children.ToList())
        {
            folder.Children.Remove(c);
            c.Parent = null;
            Entries.Insert(++index, c);
        }
        Entries.Remove(folder);
        Changed();
    }

    public void RenameEntry(EntryViewModel e)
        => Main.Prompt(e.IsFolder ? "Rename folder" : "Rename item", null, e.Name, "Rename", name => e.Name = name);

    public void EditNote(EntryViewModel e)
        => Main.Prompt("Note", "Colour, size, why you want it…", e.Note, "Save", note => e.Note = note, allowEmpty: true);

    public void Move(EntryViewModel e, int delta)
    {
        var list = e.Parent?.Children ?? Entries;
        var i = list.IndexOf(e);
        var j = Math.Clamp(i + delta, 0, list.Count - 1);
        if (i == j) return;
        list.Move(i, j);
        Changed();
    }

    [RelayCommand]
    private void Sort(string? by)
    {
        Func<EntryViewModel, object?> key = by switch
        {
            "Name" => e => e.Name,
            "Priority" => e => -e.Priority,
            "PriceDesc" => e => -(e.EffectivePrice?.Total ?? -1),
            "Added" => e => -e.Model.Added.Ticks,
            _ => e => e.EffectivePrice?.Total ?? decimal.MaxValue,
        };
        void SortList(ObservableCollection<EntryViewModel> list)
        {
            var sorted = list.OrderBy(key).ToList();
            for (int i = 0; i < sorted.Count; i++) list.Move(list.IndexOf(sorted[i]), i);
        }
        SortList(Entries);
        foreach (var f in Entries.Where(e => e.IsFolder)) SortList(f.Children);
        Changed();
    }

    /// <summary>"Gigabyte GeForce RTX 5070 Windforce" → "GeForce RTX 5070" style guess for folder names.</summary>
    internal static string FolderNameFor(string productName)
    {
        var name = productName.Split(',')[0].Trim();
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 4 ? string.Join(' ', words.Take(4)) : name;
    }
}
