using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;

namespace PriceTracker.Wishlists.Services;

/// <summary>Product pictures, cached on disk (%LocalAppData%\Wishlist\images) and in memory.</summary>
public static class ImageCache
{
    private static readonly ConcurrentDictionary<string, Task<Bitmap?>> Memory = new();

    public static string Folder => Environment.GetEnvironmentVariable("PRICETRACKER_DATA_DIR") is { Length: > 0 } dir
        ? Path.Combine(dir, "images")
        : Path.Combine(PriceTracker.Services.Storage.CacheDir, "wishlist-images");

    public static Task<Bitmap?> GetAsync(string? url)
    {
        if (string.IsNullOrEmpty(url)) return Task.FromResult<Bitmap?>(null);
        var task = Memory.GetOrAdd(url, LoadAsync);
        // Don't remember failures forever – a later refresh may succeed
        if (task.IsCompleted && task.Result is null) Memory.TryRemove(url, out _);
        return task;
    }

    /// <summary>Raw PNG bytes for exports (PDF/HTML), or null.</summary>
    public static async Task<byte[]?> GetPngAsync(string? url)
    {
        var bmp = await GetAsync(url);
        if (bmp is null) return null;
        using var ms = new MemoryStream();
        bmp.Save(ms);
        return ms.ToArray();
    }

    private static async Task<Bitmap?> LoadAsync(string url)
    {
        try
        {
            var ext = Path.GetExtension(new Uri(url).AbsolutePath);
            if (ext.Length > 6 || ext.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '.')) ext = "";
            var file = Path.Combine(Folder, Hash(url) + ext);
            byte[] bytes;
            if (File.Exists(file))
                bytes = await File.ReadAllBytesAsync(file);
            else
            {
                try { bytes = await GeizhalsClient.Shared.GetBytesAsync(url); }
                catch (HttpRequestException)
                {
                    // Pictures on shops with bot protection: try Windows' curl
                    bytes = (await Curl.GetAsync(url))?.Body ?? throw new InvalidOperationException("no image");
                }
                Directory.CreateDirectory(Folder);
                await File.WriteAllBytesAsync(file, bytes);
            }
            using var ms = new MemoryStream(bytes);
            var bitmap = new Bitmap(ms);
            if (bitmap.PixelSize.Width <= 800) return bitmap;
            // Shop pictures can be huge – keep a thumbnail-sized copy in memory
            bitmap.Dispose();
            ms.Position = 0;
            return Bitmap.DecodeToWidth(ms, 600);
        }
        catch
        {
            return null;
        }
    }

    private static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..20].ToLowerInvariant();
}
