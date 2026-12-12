using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PriceTracker.Wishlists.Services;

public enum SearchHitKind { Product, Variant, Link }

/// <summary>One autocomplete result. A variant is a group of versions (e.g. every RTX 4070 SUPER by one maker).</summary>
public sealed record SearchHit(SearchHitKind Kind, string Id, string Name, string? ImageUrl);

public sealed record Offer(decimal Price, decimal? Shipping, string Shop, string ShopUrl, string Availability, bool Available)
{
    public decimal Total => Price + (Shipping ?? 0);
}

/// <summary>Cheapest used / refurbished offer from Geizhals' "Refurbished" box.</summary>
public sealed record UsedOffer(decimal Price, string Label, string Url);

public sealed record ProductInfo(string Id, string Name, string Url, string? ImageUrl, IReadOnlyList<Offer> Offers)
{
    public UsedOffer? Used { get; init; }

    /// <summary>True for products imported from a link to another shop (no Geizhals id).</summary>
    public bool IsShopLink { get; init; }

    /// <summary>Cheapest offer; available offers win over unavailable ones.</summary>
    public Offer? Cheapest(bool includeShipping)
    {
        var pool = Offers.Any(o => o.Available) ? Offers.Where(o => o.Available) : Offers;
        return includeShipping
            ? pool.OrderBy(o => o.Total).ThenBy(o => o.Price).FirstOrDefault()
            : pool.OrderBy(o => o.Price).ThenBy(o => o.Shipping ?? decimal.MaxValue).FirstOrDefault();
    }
}

public sealed record VariantProduct(string Id, string Name, string Url, string? ImageUrl, decimal? FromPrice);

public sealed record VariantInfo(string Id, string Name, string Url, IReadOnlyList<VariantProduct> Products);

public sealed class GeizhalsException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Reads public Geizhals pages: the search autocomplete (JSON), product pages (offers incl. shipping)
/// and variant pages (all versions of a product). Requests are throttled to stay polite.
/// </summary>
public sealed partial class GeizhalsClient : IDisposable
{
    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(3);

    public static GeizhalsClient Shared { get; } = new();

    /// <summary>Reads a page through a real browser when Geizhals refuses plain requests (set by the app).</summary>
    public static Func<string, CancellationToken, Task<string?>>? BrowserFallback { get; set; }

    /// <summary>Searches through a real browser when the autocomplete is refused (set by the app).</summary>
    public static Func<string, CancellationToken, Task<IReadOnlyList<SearchHit>?>>? SearchFallback { get; set; }

    public GeizhalsClient(HttpMessageHandler? handler = null)
    {
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        { Timeout = TimeSpan.FromSeconds(25) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        _http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("de-DE,de;q=0.9,en;q=0.6");
    }

    /// <summary>geizhals.de, geizhals.at or geizhals.eu, from the settings.</summary>
    public static string Region => RegionOf(SettingsService.Current.GeizhalsDomain);

    /// <summary>"geizhals.at" → "at"; anything unknown is "de".</summary>
    public static string RegionOf(string? domain) => (domain ?? "").Trim().ToLowerInvariant() switch
    {
        var d when d.EndsWith(".at") => "at",
        var d when d.EndsWith(".eu") => "eu",
        _ => "de",
    };
    public static string BaseUrl => $"https://geizhals.{Region}";

    private static string LocationQuery()
    {
        var hlocs = SettingsService.Current.ShopCountries.Where(c => c.Length == 2).ToList();
        return hlocs.Count == 0 ? "" : "?" + string.Join("&", hlocs.Select(h => "hloc=" + h));
    }

    // ------------------------------------------------------------------ search

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string query, CancellationToken ct = default)
    {
        query = query.Trim();
        if (query.Length < 2) return [];
        var url = $"{BaseUrl}/acs?lang=de&loc={Region}&o=json&k={Uri.EscapeDataString(query)}";
        try
        {
            var json = await GetStringAsync(url, ct, ajax: true);
            return ParseSearch(json);
        }
        catch (GeizhalsException) when (SearchFallback is not null)
        {
            return await SearchFallback(query, ct) ?? throw new GeizhalsException("Geizhals is limiting requests right now. Try again in a minute.");
        }
    }

    internal static IReadOnlyList<SearchHit> ParseSearch(string json)
    {
        var hits = new List<SearchHit>();
        using var doc = JsonDocument.Parse(json);
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() < 5) continue;
            var link = row[0].GetString() ?? "";
            var name = CleanText(row[1].GetString() ?? "");
            var img = row[2].ValueKind == JsonValueKind.String ? row[2].GetString() : null;
            var flag = row[3].ValueKind == JsonValueKind.String ? row[3].GetString() : null;
            if (name.Length == 0) continue;
            if (flag == "is_variant" && VariantLinkRegex().Match(link) is { Success: true } vm)
                hits.Add(new SearchHit(SearchHitKind.Variant, vm.Groups[1].Value, name, Bigger(img)));
            else if (link.All(char.IsAsciiDigit) && link.Length > 0)
                hits.Add(new SearchHit(SearchHitKind.Product, link, name, Bigger(img)));
        }
        return hits;
    }

    // ------------------------------------------------------------------ product

    public static string ProductUrlFor(string id) => $"{BaseUrl}/x-a{id}.html";

    public async Task<ProductInfo> GetProductAsync(string id, string? knownUrl = null, CancellationToken ct = default)
    {
        // The short "a123.html" form is challenged by the bot protection, the slug form isn't.
        // "x-a123.html" redirects to the canonical slug.
        var page = knownUrl is { Length: > 0 } && knownUrl.Contains($"-a{id}.html") ? StripQuery(knownUrl) : ProductUrlFor(id);
        page = SwapRegion(page);
        var (html, finalUrl) = await GetPageAsync(page + LocationQuery(), ct);
        return ParseProduct(id, html, StripQuery(finalUrl));
    }

    internal static ProductInfo ParseProduct(string id, string html, string url)
    {
        var name = Meta(html, "og:title") is { } t ? TitleSuffix().Replace(t, "") : null;
        name ??= H1Regex().Match(html) is { Success: true } h ? CleanText(h.Groups[1].Value) : $"Product {id}";
        // A better name than og:title (which lacks the specs) sits in the offer tracking data
        if (ProductNameRegex().Match(html) is { Success: true } pn) name = WebUtility.HtmlDecode(JsUnescape(pn.Groups[1].Value)).Trim();
        var image = Meta(html, "og:image") is { } img ? StripQuery(img) : null;
        if (image is not null) image = SizeRegex().Replace(image, "-m.webp");

        var offers = new List<Offer>();
        var starts = OfferStartRegex().Matches(html).Select(m => m.Index).ToList();
        for (int i = 0; i < starts.Count; i++)
        {
            var end = i + 1 < starts.Count ? starts[i + 1] : Math.Min(html.Length, starts[i] + 20000);
            var block = html[starts[i]..end];
            var price = PriceRegex().Match(block) is { Success: true } pm ? ParsePrice(pm.Groups[1].Value) : null;
            if (price is null) continue;
            var shop = MerchantRegex().Match(block) is { Success: true } mm ? WebUtility.HtmlDecode(mm.Groups[1].Value).Trim() : "Shop";
            var link = RedirRegex().Match(block) is { Success: true } rm ? WebUtility.HtmlDecode(rm.Groups[1].Value) : url + "#offerlist";
            var payment = DeliveryPaymentRegex().Match(block) is { Success: true } dp ? dp.Groups[1].Value : "";
            decimal? shipping = null;
            if (payment.Contains("GRATISVERSAND", StringComparison.OrdinalIgnoreCase) || payment.Contains("versandkostenfrei", StringComparison.OrdinalIgnoreCase))
                shipping = 0;
            else if (ExtraCostRegex().Match(payment) is { Success: true } ec)
                shipping = ParsePrice(ec.Groups[1].Value);
            var availability = DeliveryTimeRegex().Match(block) is { Success: true } dt ? CleanText(dt.Groups[1].Value) : "";
            var available = !OfferClassRegex().Match(block).Groups[1].Value.Contains("offer--unavailable");
            offers.Add(new Offer(price.Value, shipping, shop, link, availability, available));
        }
        return new ProductInfo(id, name, url, image, offers) { Used = ParseUsed(html, name) };
    }

    /// <summary>
    /// The cheapest refurbished offer for this product. The box also lists other products (older models),
    /// so only entries whose name matches the product count.
    /// </summary>
    internal static UsedOffer? ParseUsed(string html, string productName)
    {
        // The class name also appears in the page's CSS; start at the element itself.
        var box = html.IndexOf("class=\"toplist toplist--refurbished", StringComparison.Ordinal);
        if (box < 0) return null;
        static string Norm(string s) => NonAlnumRegex().Replace(WebUtility.HtmlDecode(s).ToLowerInvariant(), " ").Trim();
        var want = Norm(productName);
        UsedOffer? best = null;
        foreach (var item in html[box..].Split("<li class=\"toplist__listitem\"").Skip(1))
        {
            var li = item.Split("</li>")[0];
            var text = ToplistNameRegex().Match(li);
            if (!text.Success) continue;
            var name = Norm(text.Groups[2].Value);
            if (name.Length == 0 || !(name == want || want.StartsWith(name) || name.StartsWith(want))) continue;
            if (PriceRegex().Match(li) is not { Success: true } pm || ParsePrice(pm.Groups[1].Value) is not { } price) continue;
            var label = ToplistLabelRegex().Match(li) is { Success: true } lm ? CleanText(lm.Groups[1].Value) : "Refurbished";
            var url = WebUtility.HtmlDecode(text.Groups[1].Value);
            if (best is null || price < best.Price) best = new UsedOffer(price, label.Length > 0 ? label : "Refurbished", url);
        }
        return best;
    }

    // ------------------------------------------------------------------ variant (group of versions)

    public async Task<VariantInfo> GetVariantAsync(string variantId, CancellationToken ct = default)
    {
        var (html, finalUrl) = await GetPageAsync($"{BaseUrl}/x-v{variantId}.html" + LocationQuery(), ct);
        return ParseVariant(variantId, html, StripQuery(finalUrl));
    }

    internal static VariantInfo ParseVariant(string id, string html, string url)
    {
        var name = Meta(html, "og:title") is { } t ? TitleSuffix().Replace(t, "") : $"Variant {id}";
        var baseUri = new Uri(url);
        var products = new List<VariantProduct>();
        var seen = new HashSet<string>();
        foreach (var article in html.Split("<article class=\"galleryview__item").Skip(1))
        {
            var link = GalleryLinkRegex().Match(article);
            if (!link.Success) continue;
            var pid = link.Groups[2].Value;
            if (!seen.Add(pid)) continue;
            // The link text is often only the version suffix ("Citrus, 256GB", "(Switch 2)");
            // the picture's title/alt carries the full product name.
            var pname = WebUtility.HtmlDecode(link.Groups[3].Value).Trim();
            string? img = null;
            if (GalleryImageRegex().Match(article) is { Success: true } im)
            {
                var tag = im.Value;
                img = AttrRegex("src").Match(tag) is { Success: true } src ? src.Groups[1].Value : null;
                var full = AttrRegex("title").Match(tag) is { Success: true } ti ? ti.Groups[1].Value
                    : AttrRegex("alt").Match(tag) is { Success: true } al ? al.Groups[1].Value : null;
                if (!string.IsNullOrWhiteSpace(full)) pname = WebUtility.HtmlDecode(full).Trim();
                else if (!pname.Contains(name, StringComparison.OrdinalIgnoreCase)) pname = $"{name} {pname}";
            }
            else if (!pname.Contains(name, StringComparison.OrdinalIgnoreCase)) pname = $"{name} {pname}";
            var price = PriceRegex().Match(article) is { Success: true } pm ? ParsePrice(pm.Groups[1].Value) : null;
            products.Add(new VariantProduct(pid, pname, new Uri(baseUri, link.Groups[1].Value).ToString(), img, price));
        }
        return new VariantInfo(id, name, url, products);
    }

    // ------------------------------------------------------------------ images

    public async Task<byte[]> GetBytesAsync(string url, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await _http.GetByteArrayAsync(url, ct); }
        finally { _gate.Release(); }
    }

    // ------------------------------------------------------------------ http

    private async Task<(string Html, string FinalUrl)> GetPageAsync(string url, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Accept.ParseAdd("text/html,application/xhtml+xml");
                using var res = await _http.SendAsync(req, ct);
                if (res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable && attempt < 2)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1.5 * (attempt + 1)), ct);
                    continue;
                }
                if (res.StatusCode == HttpStatusCode.NotFound || res.StatusCode == HttpStatusCode.Gone)
                    throw new GeizhalsException("This product no longer exists on Geizhals.");
                if (res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable
                    && BrowserFallback is { } browser)
                {
                    // Blocked as a bot: read the page through Price Tracker's built-in browser instead.
                    var viaBrowser = await browser(url, ct);
                    if (!string.IsNullOrEmpty(viaBrowser)) return (viaBrowser, url);
                }
                if (!res.IsSuccessStatusCode)
                    throw new GeizhalsException($"Geizhals answered {(int)res.StatusCode}. Try again in a moment.");
                var html = await res.Content.ReadAsStringAsync(ct);
                return (html, res.RequestMessage?.RequestUri?.ToString() ?? url);
            }
        }
        catch (HttpRequestException e) { throw new GeizhalsException("Can't reach Geizhals. Check your internet connection.", e); }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested) { throw new GeizhalsException("Geizhals took too long to answer.", e); }
        finally { _gate.Release(); }
    }

    private async Task<string> GetStringAsync(string url, CancellationToken ct, bool ajax)
    {
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                if (ajax)
                {
                    // Without these the autocomplete endpoint answers with an empty result
                    req.Headers.Referrer = new Uri(BaseUrl + "/");
                    req.Headers.Add("X-Requested-With", "XMLHttpRequest");
                    req.Headers.Accept.ParseAdd("application/json, text/javascript, */*; q=0.01");
                }
                using var res = await _http.SendAsync(req, ct);
                // Geizhals briefly answers 403/429 after many requests – wait and try again
                if (res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable && attempt < 2)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2 * (attempt + 1)), ct);
                    continue;
                }
                if (!res.IsSuccessStatusCode)
                    throw new GeizhalsException(res.StatusCode == HttpStatusCode.Forbidden
                        ? "Geizhals is limiting requests right now. Try again in a minute."
                        : $"Search failed ({(int)res.StatusCode}).");
                return await res.Content.ReadAsStringAsync(ct);
            }
        }
        catch (HttpRequestException e) { throw new GeizhalsException("Can't reach Geizhals. Check your internet connection.", e); }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested) { throw new GeizhalsException("Geizhals took too long to answer.", e); }
    }

    // ------------------------------------------------------------------ helpers

    internal static decimal? ParsePrice(string text)
    {
        var s = WebUtility.HtmlDecode(text).Replace("€", "").Replace("EUR", "").Replace(" ", "").Replace(" ", "").Trim();
        if (s.Length == 0) return null;
        // German format: 1.129,99
        s = s.Replace(".", "").Replace(",", ".");
        s = s.TrimEnd('-', '–');
        return decimal.TryParse(s, NumberStyles.Number, Invariant, out var d) ? d : null;
    }

    private static string? Meta(string html, string property)
    {
        var m = Regex.Match(html, $@"<meta\s+property=['""]{Regex.Escape(property)}['""]\s+content=['""]([^'""]*)['""]", RegexOptions.IgnoreCase);
        return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value).Replace(' ', ' ').Trim() : null;
    }

    internal static string CleanText(string s) =>
        WhitespaceRegex().Replace(WebUtility.HtmlDecode(TagRegex().Replace(s.Replace("<br>", " ").Replace("<br />", " "), "")), " ").Trim();

    /// <summary>Decodes "-" style escapes from inline JavaScript strings.</summary>
    internal static string JsUnescape(string s) =>
        JsEscapeRegex().Replace(s, m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString()).Replace("\\'", "'");

    private static string StripQuery(string url) => url.Split('?', '#')[0];

    private static string? Bigger(string? thumb) => thumb is null ? null : SizeRegex().Replace(thumb, "-m.webp");

    /// <summary>Stored links keep working when the user switches between geizhals.de / .at / .eu.</summary>
    private static string SwapRegion(string url) => GeizhalsHostRegex().Replace(url, $"https://geizhals.{Region}/");

    [GeneratedRegex(@"^v(\d+)\.html")] private static partial Regex VariantLinkRegex();
    [GeneratedRegex(@"\s+ab\s+€.*$|\s+\|\s+Preisvergleich.*$|\s+\(\d{4}\).*$")] private static partial Regex TitleSuffix();
    [GeneratedRegex(@"<h1[^>]*>(.*?)</h1>", RegexOptions.Singleline)] private static partial Regex H1Regex();
    [GeneratedRegex(@"productName:\s*'([^']+)'")] private static partial Regex ProductNameRegex();
    [GeneratedRegex(@"-(t|s|m|n|l)\.webp")] private static partial Regex SizeRegex();
    [GeneratedRegex(@"<div\s+class=""offer[ ""][^>]*?id=""offer-index-\d+""")] private static partial Regex OfferStartRegex();
    [GeneratedRegex(@"<div\s+class=""(offer[^""]*)""")] private static partial Regex OfferClassRegex();
    [GeneratedRegex(@"class=""gh_price"">([^<]+)<")] private static partial Regex PriceRegex();
    [GeneratedRegex(@"data-merchant-name=""([^""]*)""")] private static partial Regex MerchantRegex();
    [GeneratedRegex(@"href=""(https://geizhals\.[a-z]+/redir/[^""]+)""")] private static partial Regex RedirRegex();
    [GeneratedRegex(@"class=""offer__delivery-payment"">(.*?)</div>", RegexOptions.Singleline)] private static partial Regex DeliveryPaymentRegex();
    [GeneratedRegex(@"class=""offer__delivery-time"">(.*?)</div>", RegexOptions.Singleline)] private static partial Regex DeliveryTimeRegex();
    [GeneratedRegex(@"gh_extracost['""][^>]*>([^<]+)<")] private static partial Regex ExtraCostRegex();
    [GeneratedRegex(@"<a\s+href=""([^""]*-a(\d+)\.html)""\s+class=""galleryview__name-link""\s+title=""([^""]*)""")] private static partial Regex GalleryLinkRegex();
    [GeneratedRegex(@"<img\s[^>]*class=""galleryview__image""[^>]*>")] private static partial Regex GalleryImageRegex();
    private static Regex AttrRegex(string attr) => new($@"\s{attr}=""([^""]*)""", RegexOptions.IgnoreCase);
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex TagRegex();
    [GeneratedRegex(@"<div class=""toplist__text"">\s*<a\s+href=""?([^""\s>]+)""?[^>]*>\s*([^<]+?)\s*<br", RegexOptions.Singleline)] private static partial Regex ToplistNameRegex();
    [GeneratedRegex(@"toplist__link--secondary"">\s*<span[^>]*>([^<]*)</span>")] private static partial Regex ToplistLabelRegex();
    [GeneratedRegex(@"[^a-z0-9]+")] private static partial Regex NonAlnumRegex();
    [GeneratedRegex(@"\\u([0-9a-fA-F]{4})")] private static partial Regex JsEscapeRegex();
    [GeneratedRegex(@"\s+")] private static partial Regex WhitespaceRegex();
    [GeneratedRegex(@"^https://geizhals\.(de|at|eu)/")] private static partial Regex GeizhalsHostRegex();

    public void Dispose() => _http.Dispose();
}
