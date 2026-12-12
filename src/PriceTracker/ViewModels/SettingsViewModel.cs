using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media;
using PriceTracker.Services;
using PriceTracker.Wishlists.Services;
using PriceTracker.Wishlists.ViewModels;

namespace PriceTracker.ViewModels;

public sealed partial class SettingsPageViewModel : PageViewModel
{
    public override string Title => "Settings";
    private bool _loading;

    public AccentOption[] Accents => ThemeService.Accents;
    public TintOption[] Tints => ThemeService.Tints;
    public string[] Modes => ThemeService.Modes;
    public List<string> Fonts { get; } = ThemeService.AvailableFonts();
    public string[] Countries { get; } = { "DE", "AT", "FR", "NL", "BE", "ES", "IT", "FI", "IE", "PT", "LU" };
    public string[] GeizhalsDomains { get; } = { "geizhals.de", "geizhals.at", "geizhals.eu" };
    public int[] RefreshOptions { get; } = { 1, 3, 6, 12, 24 };

    [ObservableProperty] private string _themeMode = "System";
    [ObservableProperty] private AccentOption _accent = ThemeService.Accents[0];
    [ObservableProperty] private string _fontFamily = "Inter";
    [ObservableProperty] private double _fontScale = 1.0;
    [ObservableProperty] private TintOption _tint = ThemeService.Tints[0];
    [ObservableProperty] private double _uiScale = 1.0;
    [ObservableProperty] private bool _translucentSidebar;
    [ObservableProperty] private string _customAccent = "#10B981";
    [ObservableProperty] private bool _isCustomAccent;

    // Wishlists
    [ObservableProperty] private bool _shopsDe = true;
    [ObservableProperty] private bool _shopsAt;
    [ObservableProperty] private bool _shopsEu;
    [ObservableProperty] private bool _cheapestIncludesShipping = true;
    [ObservableProperty] private bool _refreshOnStartup = true;

    [ObservableProperty] private string _steamProfile = "";
    [ObservableProperty] private string _country = "DE";
    [ObservableProperty] private bool _trackKeys = true;
    [ObservableProperty] private bool _skipSteamGifts = true;
    [ObservableProperty] private string _itadApiKey = "";
    [ObservableProperty] private string _ggDealsApiKey = "";
    [ObservableProperty] private string _geizhalsDomain = "geizhals.de";

    [ObservableProperty] private int _refreshHours = 6;
    [ObservableProperty] private double _itemDealPercent = 15;
    [ObservableProperty] private double _gameDealDiscount = 60;
    [ObservableProperty] private double _keyDealPercent = 50;

    public string DataFolder => Storage.DataDir;
    public string Version => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    public bool WebViewOk => BrowserFetcher.IsAvailable;

    public SettingsPageViewModel(Tracker tracker) : base(tracker) => Reload();

    public override void Reload()
    {
        _loading = true;
        var s = Tracker.Settings;
        ThemeMode = s.ThemeMode;
        Accent = ThemeService.Accents.FirstOrDefault(a => a.Name == s.Accent) ?? ThemeService.Accents[0];
        FontFamily = Fonts.Contains(s.FontFamily) ? s.FontFamily : "Inter";
        FontScale = s.FontScale;
        Tint = ThemeService.Tints.FirstOrDefault(t => t.Name == s.Tint) ?? ThemeService.Tints[0];
        UiScale = s.UiScale;
        TranslucentSidebar = s.TranslucentSidebar;
        CustomAccent = s.CustomAccent;
        IsCustomAccent = s.Accent == "Custom";
        ShopsDe = s.ShopCountries.Contains("de");
        ShopsAt = s.ShopCountries.Contains("at");
        ShopsEu = s.ShopCountries.Contains("eu");
        CheapestIncludesShipping = s.CheapestIncludesShipping;
        RefreshOnStartup = s.RefreshOnStartup;
        SteamProfile = s.SteamProfile;
        Country = s.Country;
        TrackKeys = s.TrackKeys;
        SkipSteamGifts = s.SkipSteamGifts;
        ItadApiKey = s.ItadApiKey;
        GgDealsApiKey = s.GgDealsApiKey;
        GeizhalsDomain = s.GeizhalsDomain;
        RefreshHours = s.RefreshHours;
        ItemDealPercent = s.ItemDealPercent;
        GameDealDiscount = s.GameDealDiscount;
        KeyDealPercent = s.KeyDealPercent;
        _loading = false;
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading) return;
        var s = Tracker.Settings;
        s.ThemeMode = ThemeMode;
        s.Accent = IsCustomAccent ? "Custom" : Accent.Name;
        s.FontFamily = FontFamily;
        s.FontScale = Math.Round(FontScale, 2);
        s.Tint = Tint.Name;
        s.UiScale = Math.Round(UiScale, 2);
        s.TranslucentSidebar = TranslucentSidebar;
        if (Color.TryParse(CustomAccent.StartsWith('#') ? CustomAccent : "#" + CustomAccent, out var custom)) s.CustomAccent = ThemeService.Hex(custom);
        s.ShopCountries = new[] { ("de", ShopsDe), ("at", ShopsAt), ("eu", ShopsEu) }.Where(c => c.Item2).Select(c => c.Item1).ToList();
        s.CheapestIncludesShipping = CheapestIncludesShipping;
        s.RefreshOnStartup = RefreshOnStartup;
        s.SteamProfile = SteamProfile.Trim();
        s.Country = Country;
        s.TrackKeys = TrackKeys;
        s.SkipSteamGifts = SkipSteamGifts;
        s.ItadApiKey = ItadApiKey.Trim();
        s.GgDealsApiKey = GgDealsApiKey.Trim();
        s.GeizhalsDomain = GeizhalsDomain;
        s.RefreshHours = RefreshHours;
        s.ItemDealPercent = (int)Math.Round(ItemDealPercent);
        s.GameDealDiscount = (int)Math.Round(GameDealDiscount);
        s.KeyDealPercent = (int)Math.Round(KeyDealPercent);
        Storage.SaveSettings(s);

        if (e.PropertyName is nameof(ThemeMode) or nameof(Accent) or nameof(FontFamily) or nameof(FontScale)
            or nameof(Tint) or nameof(UiScale) or nameof(TranslucentSidebar) or nameof(CustomAccent) or nameof(IsCustomAccent))
            ThemeService.Apply(s);
        if (e.PropertyName is nameof(GeizhalsDomain) or nameof(ShopsDe) or nameof(ShopsAt) or nameof(ShopsEu) or nameof(CheapestIncludesShipping))
        {
            // Search results and cheapest offers depend on these
            SearchViewModel.ProductCache.Clear();
            SearchViewModel.VariantCache.Clear();
        }
        if (e.PropertyName is nameof(CheapestIncludesShipping))
            foreach (var l in App.Wishlists?.Lists ?? [])
            {
                foreach (var p in l.AllProducts) p.RaisePrice();
                l.RaiseTotals();
            }
        if (e.PropertyName is nameof(ItemDealPercent) or nameof(GameDealDiscount) or nameof(KeyDealPercent))
            App.Main?.ReloadPages();
    }

    [RelayCommand] private void SetMode(string mode) => ThemeMode = mode;
    [RelayCommand] private void SetAccent(AccentOption a) => Accent = a;

    partial void OnAccentChanged(AccentOption value) { if (!_loading) IsCustomAccent = false; }
    partial void OnCustomAccentChanged(string value)
    {
        if (!_loading && Color.TryParse(value.StartsWith('#') ? value : "#" + value, out _)) IsCustomAccent = true;
        OnPropertyChanged(nameof(CustomAccentBrush));
    }
    public IBrush CustomAccentBrush => new SolidColorBrush(Color.TryParse(CustomAccent.StartsWith('#') ? CustomAccent : "#" + CustomAccent, out var c) ? c : Colors.Gray);
    [RelayCommand] private void UseCustomAccent() => IsCustomAccent = true;
    public string UiScaleText => $"{UiScale:P0}";
    partial void OnUiScaleChanged(double value) => OnPropertyChanged(nameof(UiScaleText));

    [RelayCommand] private Task RefreshWishlists() => App.Wishlists?.RefreshAllAsync() ?? Task.CompletedTask;

    [RelayCommand]
    private void ClearImageCache()
    {
        try { if (Directory.Exists(ImageCache.Folder)) Directory.Delete(ImageCache.Folder, true); } catch { /* in use */ }
        App.Main?.SetStatus("Picture cache cleared");
    }
    [RelayCommand] private void OpenDataFolder() => Links.Open(new Uri(Storage.DataDir).AbsoluteUri);
    [RelayCommand] private void OpenGgDeals() => Links.Open(GgDealsService.ApiPage);
    [RelayCommand] private void OpenItad() => Links.Open("https://isthereanydeal.com/apps/my/");
    [RelayCommand] private void OpenRepo() => Links.Open("https://github.com/HenningDev1/PriceTracker");
    [RelayCommand] private Task ImportWishlist() => Tracker.SyncWishlistAsync();

    [RelayCommand]
    private void ResetAppearance()
    {
        FontFamily = "Inter";
        FontScale = 1.0;
        Accent = ThemeService.Accents[0];
        IsCustomAccent = false;
        Tint = ThemeService.Tints[0];
        UiScale = 1.0;
        TranslucentSidebar = false;
        ThemeMode = "System";
    }
}
