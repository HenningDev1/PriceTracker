using System.Text.Json;
using System.Text.Json.Serialization;
using PriceTracker.Models;
using PriceTracker.Wishlists.Models;

namespace PriceTracker.Wishlists.Services;

/// <summary>JSON helpers for the wishlist file (wishlists.json in Price Tracker's data folder).</summary>
public static class WishStorage
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Folder => PriceTracker.Services.Storage.DataDir;

    public static T Load<T>(string path) where T : new()
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) ?? new T();
        }
        catch
        {
            // corrupt file – start fresh, keep a backup
            try { File.Copy(path, path + ".bak", overwrite: true); } catch { /* ignore */ }
        }
        return new T();
    }

    public static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>The app's settings (shared with the rest of Price Tracker).</summary>
public static class SettingsService
{
    public static AppSettings Current => PriceTracker.Services.ThemeService.Current;
    public static void Save()
    {
        try { PriceTracker.Services.Storage.SaveSettings(Current); } catch { /* ignore */ }
    }
}

/// <summary>All wishlists, saved to wishlists.json (debounced).</summary>
public static class WishlistStore
{
    public static WishlistBook Book { get; private set; } = new();

    public static string FilePath => Path.Combine(WishStorage.Folder, "wishlists.json");

    private static Avalonia.Threading.DispatcherTimer? _saveTimer;

    public static void Load(bool ensureOne = true)
    {
        Book = WishStorage.Load<WishlistBook>(FilePath);
        if (ensureOne) EnsureOne();
    }

    public static void EnsureOne()
    {
        if (Book.Lists.Count == 0)
            Book.Lists.Add(new Wishlist { Name = "My Wishlist", Description = "Things I'd love to have" });
    }

    /// <summary>
    /// Saves shortly after the last change so typing doesn't write on every key press.
    /// Runs on the UI thread, where the data is changed, so it never serializes a half-edited list.
    /// </summary>
    public static void SaveSoon()
    {
        if (_saveTimer is null)
        {
            _saveTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _saveTimer.Tick += (_, _) => SaveNow();
        }
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public static void SaveNow()
    {
        _saveTimer?.Stop();
        try { WishStorage.Save(FilePath, Book); } catch { /* disk full / locked – try again next change */ }
    }

    /// <summary>Every product on every list, folders opened up.</summary>
    public static IEnumerable<WishEntry> AllProducts() =>
        Book.Lists.SelectMany(l => l.Entries).SelectMany(e => e.IsFolder ? e.Children : [e]);
}
