using Avalonia.Threading;
using PriceTracker.Models;

namespace PriceTracker.Services;

/// What the tracker needs from the wishlist page.
public interface IWishlistSource
{
    bool HasProducts { get; }
    /// Refreshes every product; returns how many couldn't be loaded.
    Task<int> RefreshAllAsync(bool quiet);
    /// Loads Geizhals' price history for products that don't have it yet; returns how many got one.
    Task<int> BackfillHistoryAsync();
}

/// Owns the tracked data and keeps it fresh. All members are used from the UI thread.
public sealed class Tracker
{
    public AppData Data { get; }
    public AppSettings Settings { get; }

    public event Action? DataChanged;
    public event Action<string>? StatusChanged;
    public event Action<bool>? BusyChanged;

    private bool _busy;
    public bool IsBusy
    {
        get => _busy;
        private set { _busy = value; BusyChanged?.Invoke(value); }
    }

    private readonly DispatcherTimer _timer;
    public bool AutoRefreshEnabled { get; set; } = true;

    public Tracker(AppData data, AppSettings settings)
    {
        Data = data;
        Settings = settings;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _timer.Tick += async (_, _) => await AutoRefreshAsync();
    }

    public void Start()
    {
        _timer.Start();
        Dispatcher.UIThread.Post(async () =>
        {
            await Task.Delay(1500);
            await AutoRefreshAsync();
        });
    }

    private async Task AutoRefreshAsync()
    {
        if (!AutoRefreshEnabled || IsBusy) return;
        if (Data.Games.Count == 0 && Wishlists is not { HasProducts: true } && string.IsNullOrWhiteSpace(Settings.SteamProfile)) return;
        var due = Data.LastRefresh == null || DateTime.Now - Data.LastRefresh > TimeSpan.FromHours(Math.Max(1, Settings.RefreshHours));
        if (due) { await RefreshAllAsync(syncWishlist: true); return; }

        var gamesMissing = Data.Games.Where(g => (g.GgHistoryFetched == null || (g.SteamHistoryFetched == null && !string.IsNullOrWhiteSpace(Settings.ItadApiKey))) && !g.IsFree && _historyTried.Add("game:" + g.AppId)).ToList();
        if (gamesMissing.Count > 0)
            await RunAsync(async () => { await FetchGameHistoriesAsync(gamesMissing); Status("Game price histories loaded"); });
        // Products that have never had Geizhals' own history (added before it existed, or the fetch failed):
        // pick it up now instead of waiting for the next scheduled refresh. Tried once per app run.
        if (Wishlists != null && !_wishlistHistoryTried)
        {
            _wishlistHistoryTried = true;
            await RunAsync(async () =>
            {
                int n = await Wishlists.BackfillHistoryAsync();
                if (n > 0) Status($"Loaded Geizhals price history for {n} item(s)");
            });
        }
    }

    private bool _wishlistHistoryTried;

    private readonly HashSet<string> _historyTried = new();

    public void Save() => Storage.SaveData(Data);

    /// Lets the pages (deal list, badges) know that prices changed.
    public void NotifyChanged() => DataChanged?.Invoke();

    private void Status(string s) => StatusChanged?.Invoke(s);

    // ---------- history ----------

    public static void Record(List<PricePoint> history, decimal? a, decimal? b)
    {
        if (a == null && b == null) return;
        var now = DateTime.Now;
        var last = history.Count > 0 ? history[^1] : null;
        if (last != null && last.A == a && last.B == b && now - last.Time < TimeSpan.FromHours(20)) return;
        history.Add(new PricePoint { Time = now, A = a, B = b });
    }

    // ---------- all ----------

    public async Task RefreshAllAsync(bool syncWishlist)
    {
        if (IsBusy) return;
        IsBusy = true;
        var errors = new List<string>();
        try
        {
            if (syncWishlist && !string.IsNullOrWhiteSpace(Settings.SteamProfile))
            {
                try { await SyncWishlistCoreAsync(); }
                catch (Exception ex) { errors.Add("Steam wishlist: " + ex.Message); }
            }
            try { await RefreshGamesCoreAsync(); }
            catch (Exception ex) { errors.Add("Games: " + ex.Message); }
            try { await RefreshWishlistsCoreAsync(); }
            catch (Exception ex) { errors.Add("Wishlists: " + ex.Message); }
            Data.LastRefresh = DateTime.Now;
            Save();
        }
        finally
        {
            IsBusy = false;
            DataChanged?.Invoke();
            Status(errors.Count == 0 ? $"Updated {DateTime.Now:HH:mm}" : string.Join("  Â·  ", errors));
        }
    }

    public async Task RunAsync(Func<Task> work)
    {
        if (IsBusy) return;
        IsBusy = true;
        try { await work(); Save(); }
        catch (Exception ex) { Status(ex.Message); }
        finally
        {
            IsBusy = false;
            DataChanged?.Invoke();
        }
    }

    // ---------- games ----------

    public Task SyncWishlistAsync() => RunAsync(async () =>
    {
        int added = await SyncWishlistCoreAsync();
        await RefreshGamesCoreAsync();
        Status(added > 0 ? $"Imported {added} game(s) from your wishlist" : "Wishlist is up to date");
    });

    private async Task<int> SyncWishlistCoreAsync()
    {
        Status("Reading your Steam wishlistâ€¦");
        var id = await SteamService.ResolveSteamIdAsync(Settings.SteamProfile);
        var ids = await SteamService.GetWishlistAsync(id);
        var set = ids.ToHashSet();
        // Games that left the wishlist (bought or removed) stop being tracked; manually added games stay.
        Data.Games.RemoveAll(g => g.FromWishlist && !set.Contains(g.AppId));
        int added = 0;
        foreach (var appId in ids)
        {
            var existing = Data.Games.FirstOrDefault(g => g.AppId == appId);
            if (existing != null) { existing.FromWishlist = true; continue; }
            Data.Games.Add(new GameEntry { AppId = appId, Name = $"App {appId}", FromWishlist = true });
            added++;
        }
        return added;
    }

    public Task AddGameAsync(int appId, string name) => RunAsync(async () =>
    {
        if (Data.Games.Any(g => g.AppId == appId)) { Status($"{name} is already tracked"); return; }
        var game = new GameEntry { AppId = appId, Name = name };
        Data.Games.Add(game);
        await RefreshGamesCoreAsync(new[] { game });
        Status($"Tracking {game.Name}");
    });

    public void RemoveGame(GameEntry g)
    {
        Data.Games.Remove(g);
        Save();
        DataChanged?.Invoke();
    }

    public Task RefreshGamesAsync() => RunAsync(async () =>
    {
        await RefreshGamesCoreAsync();
        Status($"Games updated {DateTime.Now:HH:mm}");
    });

    private async Task RefreshGamesCoreAsync(IReadOnlyList<GameEntry>? only = null)
    {
        var games = (only ?? Data.Games).ToList();
        if (games.Count == 0) return;

        Status("Checking Steam pricesâ€¦");
        var apps = (await SteamService.GetAppsAsync(games.Select(g => g.AppId).ToList(), Settings.Country))
            .ToDictionary(a => a.AppId);
        foreach (var g in games)
        {
            if (!apps.TryGetValue(g.AppId, out var a)) continue;
            g.Name = a.Name;
            g.CoverUrl = a.Cover ?? g.CoverUrl;
            g.SteamPrice = a.Price;
            g.SteamRegular = a.Regular;
            g.Discount = a.Discount;
            g.IsFree = a.IsFree;
            g.Unreleased = a.Unreleased;
        }
        DataChanged?.Invoke();

        if (!string.IsNullOrWhiteSpace(Settings.ItadApiKey))
        {
            Status("Looking up all-time lowsâ€¦");
            try
            {
                var lows = await ItadService.GetSteamLowsAsync(Settings.ItadApiKey, games.Select(g => g.AppId), Settings.Country);
                foreach (var g in games)
                    if (lows.TryGetValue(g.AppId, out var low)) g.SteamHistoricLow = low;
            }
            catch { /* optional source */ }
        }

        // GG.deals (official API, one request for up to 100 games): key prices + real all-time lows.
        var gg = new Dictionary<int, GgPrices>();
        string? ggError = null;
        if (!string.IsNullOrWhiteSpace(Settings.GgDealsApiKey))
        {
            Status("Checking GG.dealsâ€¦");
            try { gg = await GgDealsService.GetPricesAsync(Settings.GgDealsApiKey, games.Select(g => g.AppId).ToList(), Settings.Country); }
            catch (Exception ex) { ggError = ex.Message; Status(ex.Message); }
        }

        int i = 0;
        foreach (var g in games)
        {
            i++;
            g.LastError = ggError;
            bool keyFresh = false;
            if (gg.TryGetValue(g.AppId, out var ggp))
            {
                g.GgDealsUrl = ggp.Url;
                g.KeyHistoricLow = ggp.HistoricalKeyshops;
                // ITAD's low is Steam-specific; GG.deals' retail low covers all official stores â€“ use it if ITAD has none.
                if (string.IsNullOrWhiteSpace(Settings.ItadApiKey)) g.SteamHistoricLow = ggp.HistoricalRetail;
                // With "Skip AlterGifts" the price comes from the offer list (below), not this mixed value.
                if (Settings.TrackKeys && ggp.CurrentKeyshops.HasValue && !(Settings.SkipSteamGifts && BrowserFetcher.IsAvailable))
                {
                    g.KeyPrice = ggp.CurrentKeyshops;
                    g.KeyShop = "Key shops via GG.deals";
                    g.KeyOffers = 0;
                    g.KeySource = "GG.deals";
                    keyFresh = true;
                }
            }
            bool fromOfferList = Settings.TrackKeys && Settings.SkipSteamGifts && BrowserFetcher.IsAvailable && !g.IsFree && g.GgDealsUrl != null;
            if (Settings.TrackKeys && !g.IsFree && !keyFresh && !fromOfferList)
            {
                Status($"Checking key prices {i}/{games.Count} Â· {g.Name}");
                try
                {
                    g.KeyPageUrl ??= await KeyForSteamService.FindPageAsync(g.Name);
                    if (g.KeyPageUrl != null)
                    {
                        var offer = await KeyForSteamService.GetOffersAsync(g.KeyPageUrl);
                        g.KeyPrice = offer?.LowPrice;
                        g.KeyShop = offer?.Shop;
                        g.KeyOffers = offer?.Offers ?? 0;
                        g.KeySource = "KeyForSteam";
                        keyFresh = true;
                    }
                }
                catch (Exception ex) { g.LastError = "Keys: " + (ggError != null ? ggError + " â€” " : "") + ex.Message; }
            }
            g.LastChecked = DateTime.Now;
            // Only record key prices we actually just saw (a stale value would fake a flat line).
            if (!fromOfferList) Record(g.History, g.SteamPrice, keyFresh ? g.KeyPrice : null);
            if (i % 5 == 0) { Save(); DataChanged?.Invoke(); }
        }
        await FetchGameHistoriesAsync(games);
    }

    /// GG.deals' long-term price chart, at most once a day per game (read through the built-in browser).
    private async Task FetchGameHistoriesAsync(IReadOnlyList<GameEntry> games)
    {
        if (!string.IsNullOrWhiteSpace(Settings.ItadApiKey))
        {
            var steamDue = games.Where(g => !g.IsFree && (g.SteamHistoryFetched == null || DateTime.Now - g.SteamHistoryFetched > TimeSpan.FromHours(20))).ToList();
            int k = 0;
            foreach (var g in steamDue)
            {
                k++;
                Status($"Loading Steam price history {k}/{steamDue.Count} Â· {g.Name}");
                try
                {
                    g.ItadId ??= await ItadService.LookupAsync(Settings.ItadApiKey, g.AppId);
                    if (g.ItadId != null)
                    {
                        var h = await ItadService.GetSteamHistoryAsync(Settings.ItadApiKey, g.ItadId, Settings.Country);
                        if (h.Count > 0) g.SteamHistory = h;
                    }
                    g.SteamHistoryFetched = DateTime.Now;
                }
                catch { /* optional; tried again next refresh */ }
                if (k % 10 == 0) { Save(); DataChanged?.Invoke(); }
                await Task.Delay(300);
            }
        }
        if (!BrowserFetcher.IsAvailable) return;
        static bool HistoryDue(GameEntry g) => g.GgHistoryFetched == null || DateTime.Now - g.GgHistoryFetched > TimeSpan.FromHours(20);
        bool offerList = Settings.TrackKeys && Settings.SkipSteamGifts;
        var due = games.Where(g => !g.IsFree && (HistoryDue(g) || (offerList && g.GgDealsUrl != null))).ToList();
        int n = 0;
        foreach (var g in due)
        {
            n++;
            Status(offerList ? $"Checking keys (no AlterGifts) {n}/{due.Count} Â· {g.Name}" : $"Loading price history {n}/{due.Count} Â· {g.Name}");
            bool wantHistory = HistoryDue(g);
            try
            {
                var (offers, h) = await GgDealsService.GetPageAsync(g.GgDealsUrl ?? GgDealsService.GameUrl(g.AppId), wantHistory);
                if (wantHistory)
                {
                    if (h is { Count: > 0 }) g.GgHistory = h;
                    g.GgHistoryFetched = DateTime.Now;
                }
                if (offerList && g.GgDealsUrl != null)
                {
                    var keys = offers.Where(o => !o.IsAlterGift).OrderBy(o => o.Price).ToList();
                    var best = keys.FirstOrDefault();
                    g.KeyPrice = best?.Price;
                    g.KeyShop = best == null ? (offers.Count > 0 ? "Only AlterGifts listed" : null) : best.Shop;
                    g.KeyOffers = keys.Count;
                    g.KeyOfferUrl = best?.Url;
                    g.KeySource = "GG.deals";
                    Record(g.History, g.SteamPrice, g.KeyPrice);
                }
            }
            catch (Exception ex) { if (offerList) g.LastError = "Keys: " + ex.Message; }
            if (n % 5 == 0) { Save(); DataChanged?.Invoke(); }
            if (n < due.Count) await Task.Delay(1500);
        }
    }

    // ---------- wishlists ----------

    /// The wishlist page refreshes its products itself; the tracker only decides when.
    public IWishlistSource? Wishlists { get; set; }

    private async Task RefreshWishlistsCoreAsync()
    {
        if (Wishlists is not { HasProducts: true } w) return;
        Status("Checking wishlist pricesâ€¦");
        var failed = await w.RefreshAllAsync(quiet: true);
        if (failed > 0) throw new InvalidOperationException($"{failed} price(s) couldn't be loaded");
    }
}
