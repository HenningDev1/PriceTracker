using System.Diagnostics;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PriceTracker.Services;
using PriceTracker.Wishlists.Services;

namespace PriceTracker.Wishlists.ViewModels;

/// <summary>Selectable chip in a picker (cover, icon, pattern, accent …).</summary>
public sealed partial class Choice(object value, string name, Action<Choice> onPick) : ObservableObject
{
    public object Value { get; } = value;
    public string Name { get; } = name;
    [ObservableProperty] private bool _isSelected;
    [RelayCommand] private void Pick() => onPick(this);

    // Typed views of Value for compiled bindings
    public CoverOption? Cover => Value as CoverOption;
    public IconOption? Icon => Value as IconOption;
    public TitleStyleOption? TitleStyle => Value as TitleStyleOption;
    public string? Text => Value as string;
    public ExportFormat? Format => Value as ExportFormat;
    public IBrush? Brush => Value switch { AccentOption a => a.Brush, TintOption t => t.Brush, CoverOption c => c.Brush, _ => null };
}

/// <summary>The "Decorate" sheet: name, cover, icon, pattern, layout and title font of a wishlist.</summary>
public sealed partial class DecorateViewModel : ViewModelBase
{
    private readonly WishlistsViewModel _main;
    public WishlistViewModel List { get; }

    public IReadOnlyList<Choice> Covers { get; }
    public IReadOnlyList<Choice> Icons { get; }
    public IReadOnlyList<Choice> Patterns { get; }
    public IReadOnlyList<Choice> TitleStyles { get; }

    public DecorateViewModel(WishlistViewModel list, WishlistsViewModel main)
    {
        List = list;
        _main = main;
        var d = list.Decor;
        Covers = Make(Decor.Covers, c => c.Name, d.Cover, c => d.Cover = c.Name);
        Icons = Make(Decor.Icons, i => i.Name, d.Icon, i => d.Icon = i.Name);
        Patterns = Make(Decor.Patterns, p => p, d.Pattern, p => d.Pattern = p);
        TitleStyles = Make(Decor.TitleStyles, t => t.Name, d.TitleStyle, t => d.TitleStyle = t.Name);
    }

    private IReadOnlyList<Choice> Make<T>(IEnumerable<T> items, Func<T, string> name, string current, Action<T> set) where T : notnull
    {
        List<Choice> list = [];
        foreach (var item in items)
        {
            var choice = new Choice(item, name(item), c =>
            {
                foreach (var other in list) other.IsSelected = other == c;
                set((T)c.Value);
                List.RaiseDecor();
            });
            choice.IsSelected = name(item) == current;
            list.Add(choice);
        }
        return list;
    }

    public string Name { get => List.Name; set => List.Name = value; }
    public string Description { get => List.Description; set => List.Description = value; }

    public bool IsGrid
    {
        get => List.Decor.Layout == "Grid";
        set { List.Decor.Layout = value ? "Grid" : "List"; OnPropertyChanged(); OnPropertyChanged(nameof(IsList)); List.RaiseDecor(); }
    }

    public bool IsList { get => !IsGrid; set => IsGrid = !value; }

    public bool ShowImages { get => List.Decor.ShowImages; set { List.Decor.ShowImages = value; List.RaiseDecor(); } }
    public bool ShowShipping { get => List.Decor.ShowShipping; set { List.Decor.ShowShipping = value; List.RaiseDecor(); } }
    public bool ShowNotes { get => List.Decor.ShowNotes; set { List.Decor.ShowNotes = value; List.RaiseDecor(); } }
    public bool TintedCards { get => List.Decor.TintedCards; set { List.Decor.TintedCards = value; List.RaiseDecor(); } }
    public bool Ranked { get => List.Decor.Ranked; set { List.Decor.Ranked = value; List.RaiseDecor(); } }

    [RelayCommand]
    private void Surprise()
    {
        var r = Random.Shared;
        Covers[r.Next(Covers.Count)].PickCommand.Execute(null);
        Icons[r.Next(Icons.Count)].PickCommand.Execute(null);
        Patterns[1 + r.Next(Patterns.Count - 1)].PickCommand.Execute(null);
        TitleStyles[r.Next(TitleStyles.Count)].PickCommand.Execute(null);
    }

    [RelayCommand] private void Done() => _main.CloseOverlay();
}

public sealed record ExportFormat(string Name, string Extension, string Description, string Icon);

/// <summary>The "Export" sheet.</summary>
public sealed partial class ExportViewModel : ViewModelBase
{
    private readonly WishlistsViewModel _main;
    public WishlistViewModel List { get; }

    public static readonly IReadOnlyList<ExportFormat> AllFormats =
    [
        new("PDF", "pdf", "Print-ready document with pictures", "Doc"),
        new("Image", "png", "Your decorated list as a picture", "Photo"),
        new("Web page", "html", "Decorated page with links, opens in any browser", "Globe"),
        new("Markdown", "md", "For notes apps, GitHub, Discord …", "Hash"),
        new("Spreadsheet", "csv", "Excel, Numbers, Google Sheets", "Table"),
        new("Text", "txt", "Plain text, easy to paste anywhere", "Text"),
        new("Wishlist file", "json", "Backup or share with another Wishlist user", "Box"),
    ];

    public IReadOnlyList<Choice> Formats { get; }

    [ObservableProperty] private bool _includeImages = true;
    [ObservableProperty] private bool _includeLinks = true;
    [ObservableProperty] private bool _includeNotes = true;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private ExportFormat _selected;

    public ExportViewModel(WishlistViewModel list, WishlistsViewModel main)
    {
        List = list;
        _main = main;
        _selected = AllFormats[0];
        List<Choice> formats = [];
        foreach (var f in AllFormats)
        {
            formats.Add(new Choice(f, f.Name, c =>
            {
                foreach (var o in formats) o.IsSelected = o == c;
                Selected = (ExportFormat)c.Value;
            }) { IsSelected = f == _selected });
        }
        Formats = formats;
    }

    public bool SupportsImages => Selected.Extension is "pdf" or "html" or "png";
    partial void OnSelectedChanged(ExportFormat value) => OnPropertyChanged(nameof(SupportsImages));

    [RelayCommand] private void Cancel() => _main.CloseOverlay();

    [RelayCommand]
    private async Task Export()
    {
        if (_main.PickSaveFile is null) return;
        var path = await _main.PickSaveFile($"Export “{List.Name}”", ExportService.SafeFileName(List.Name), Selected.Extension);
        if (path is null) return;
        IsBusy = true;
        try
        {
            var options = new ExportOptions(IncludeImages && SupportsImages, IncludeLinks, IncludeNotes);
            await ExportService.ExportAsync(List, Selected.Extension, path, options);
            _main.CloseOverlay();
            _main.Toast($"Exported to {Path.GetFileName(path)}");
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false }); } catch { /* ignore */ }
        }
        catch (Exception e)
        {
            _main.Toast("Export failed: " + e.Message);
        }
        finally { IsBusy = false; }
    }
}
