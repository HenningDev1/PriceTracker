using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PriceTracker.Wishlists.Services;

/// <summary>
/// Imports a product from a link to any online shop (not Geizhals): name, product picture and price.
/// Reads what shops publish for search engines and link previews – schema.org JSON-LD first,
/// then Open Graph / product meta tags, then the page title and the link itself.
/// </summary>
public static partial class LinkImporter
{
    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36";
    private const int MaxPageBytes = 6 * 1024 * 1024;

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            UseCookies = true,
            CookieContainer = new CookieContainer(),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        http.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("de-DE,de;q=0.9,en;q=0.7");
        http.DefaultRequestHeaders.TryAddWithoutValidation("Upgrade-Insecure-Requests", "1");
        http.DefaultRequestHeaders.TryAddWithoutValidation("Sec-Fetch-Dest", "document");
        http.DefaultRequestHeaders.TryAddWithoutValidation("Sec-Fetch-Mode", "navigate");
        http.DefaultRequestHeaders.TryAddWithoutValidation("Sec-Fetch-Site", "none");
        return http;
    }

    /// <summary>Turns pasted text into a shop link, or null when it isn't one (Geizhals links are handled elsewhere).</summary>
    public static Uri? AsShopLink(string text)
    {
        text = text.Trim();
        if (text.Contains(' ') || text.Length < 8) return null;
        if (text.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || !uri.Host.Contains('.')) return null;
        if (uri.Host.Contains("geizhals.", StringComparison.OrdinalIgnoreCase)) return null;
        return uri;
    }

    public static async Task<ProductInfo> GetAsync(string url, CancellationToken ct = default)
    {
        var uri = AsShopLink(url) ?? throw new GeizhalsException("That doesn't look like a shop link.");
        string? html = null;
        Uri final = uri;
        try
        {
            using var res = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            final = res.RequestMessage?.RequestUri ?? uri;
            if (res.IsSuccessStatusCode) html = await ReadLimitedAsync(res, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }

        // Bot protection (Cloudflare & co.) often turns .NET away but lets Windows' own curl through
        if (html is null || LooksBlocked(html))
        {
            if (await Curl.GetAsync(uri.ToString(), ct) is { } viaCurl && !LooksBlocked(Encoding.UTF8.GetString(viaCurl.Body)))
            {
                html = Encoding.UTF8.GetString(viaCurl.Body);
                final = viaCurl.FinalUrl;
            }
            else
                // Still no luck: the link itself tells us the product – keep what we can
                return FromLinkOnly(uri);
        }
        return Parse(html, final.ToString());
    }

    private static bool LooksBlocked(string html)
        => html.Length < 20000 && (html.Contains("<title>Just a moment", StringComparison.OrdinalIgnoreCase)
                                   || html.Contains("challenge-platform", StringComparison.OrdinalIgnoreCase)
                                   || html.Contains("captcha", StringComparison.OrdinalIgnoreCase));

    private static async Task<string> ReadLimitedAsync(HttpResponseMessage res, CancellationToken ct)
    {
        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0 && buffer.Length < MaxPageBytes)
            buffer.Write(chunk, 0, read);
        var charset = res.Content.Headers.ContentType?.CharSet?.Trim('"');
        Encoding enc;
        try { enc = charset is { Length: > 0 } ? Encoding.GetEncoding(charset) : Encoding.UTF8; }
        catch { enc = Encoding.UTF8; }
        return enc.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    // ------------------------------------------------------------------ parsing

    internal static ProductInfo Parse(string html, string url)
    {
        var uri = new Uri(url);
        var shop = Meta(html, "og:site_name") ?? ShopFromHost(uri);

        string? name = null, image = null, availability = null;
        decimal? price = null, shipping = null;

        // 1) schema.org Product data (most shops have it)
        foreach (var product in JsonLdProducts(html))
        {
            if (name is null && Str(product, "name") is { } n)
            {
                // Some shops leave the maker out of the name ("fēnix 8 …" instead of "Garmin fēnix 8 …")
                var brand = product.TryGetProperty("brand", out var b)
                    ? b.ValueKind == JsonValueKind.String ? b.GetString() : b.ValueKind == JsonValueKind.Object ? Str(b, "name") : null
                    : null;
                name = brand is { Length: > 1 } && !n.Contains(brand, StringComparison.OrdinalIgnoreCase) ? $"{brand} {n}" : n;
            }
            image ??= ImageOf(product);
            if (price is null && OfferOf(product) is { } offer)
            {
                price = Num(offer, "price") ?? Num(offer, "lowPrice")
                    ?? (offer.TryGetProperty("priceSpecification", out var ps) ? FirstObject(ps) is { } spec ? Num(spec, "price") : null : null);
                shipping = ShippingOf(offer);
                availability = Str(offer, "availability") is { } av ? AvailabilityText(av) : null;
            }
        }

        // 2) Open Graph / product meta tags / microdata
        name ??= Meta(html, "og:title") ?? Meta(html, "twitter:title")
                 ?? (TitleRegex().Match(html) is { Success: true } t ? Clean(t.Groups[1].Value) : null);
        image ??= Meta(html, "og:image") ?? Meta(html, "og:image:secure_url") ?? Meta(html, "twitter:image")
                  ?? (ItempropRegex("image").Match(html) is { Success: true } ii ? ii.Groups[1].Value : null);
        price ??= ParsePrice(Meta(html, "product:price:amount") ?? Meta(html, "og:price:amount")
                  ?? (ItempropRegex("price").Match(html) is { Success: true } ip ? ip.Groups[1].Value : null));

        name = name is null ? null : TidyName(Clean(name), shop);
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, shop, StringComparison.OrdinalIgnoreCase))
            name = NameFromLink(uri) ?? shop;
        if (image is not null && Uri.TryCreate(uri, WebUtility.HtmlDecode(image.Trim()), out var imgUri)) image = imgUri.ToString();

        IReadOnlyList<Offer> offers = price is { } p and > 0
            ? [new Offer(p, shipping, shop, url, availability ?? "", availability is null || !availability.Contains("not", StringComparison.OrdinalIgnoreCase))]
            : [];
        return new ProductInfo(url, name, url, image, offers) { IsShopLink = true };
    }

    /// <summary>When a shop doesn't let us read the page: a name from the link, no picture or price.</summary>
    internal static ProductInfo FromLinkOnly(Uri uri)
        => new(uri.ToString(), NameFromLink(uri) ?? ShopFromHost(uri), uri.ToString(), null, []) { IsShopLink = true };

    private static IEnumerable<JsonElement> JsonLdProducts(string html)
    {
        var options = new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
        foreach (Match m in JsonLdRegex().Matches(html))
        {
            JsonDocument doc;
            try { doc = JsonDocument.Parse(m.Groups[1].Value.Trim(), options); }
            catch { continue; }
            var found = new List<JsonElement>();
            Collect(doc.RootElement, found, 0);
            foreach (var f in found) yield return f;
        }
    }

    private static void Collect(JsonElement e, List<JsonElement> found, int depth)
    {
        if (depth > 6) return;
        if (e.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in e.EnumerateArray()) Collect(item, found, depth + 1);
            return;
        }
        if (e.ValueKind != JsonValueKind.Object) return;
        if (IsType(e, "Product") || IsType(e, "ProductGroup")) found.Add(e.Clone());
        foreach (var key in new[] { "@graph", "mainEntity", "itemListElement", "item", "hasVariant" })
            if (e.TryGetProperty(key, out var child)) Collect(child, found, depth + 1);
    }

    private static bool IsType(JsonElement e, string type)
    {
        if (!e.TryGetProperty("@type", out var t)) return false;
        return t.ValueKind switch
        {
            JsonValueKind.String => t.GetString()?.EndsWith(type, StringComparison.OrdinalIgnoreCase) == true,
            JsonValueKind.Array => t.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.String && x.GetString()?.EndsWith(type, StringComparison.OrdinalIgnoreCase) == true),
            _ => false,
        };
    }

    private static JsonElement? OfferOf(JsonElement product)
    {
        if (product.TryGetProperty("offers", out var offers) && FirstObject(offers) is { } o)
        {
            // An AggregateOffer may list the real offers inside
            if (Num(o, "price") is null && Num(o, "lowPrice") is null && o.TryGetProperty("offers", out var inner) && FirstObject(inner) is { } io) return io;
            return o;
        }
        if (product.TryGetProperty("hasVariant", out var variants) && FirstObject(variants) is { } v) return OfferOf(v);
        return null;
    }

    private static decimal? ShippingOf(JsonElement offer)
    {
        if (!offer.TryGetProperty("shippingDetails", out var sd) || FirstObject(sd) is not { } details) return null;
        if (!details.TryGetProperty("shippingRate", out var rate)) return null;
        return rate.ValueKind == JsonValueKind.Object ? Num(rate, "value") : null;
    }

    private static string? ImageOf(JsonElement product)
    {
        if (!product.TryGetProperty("image", out var img)) return null;
        var first = img.ValueKind == JsonValueKind.Array ? img.EnumerateArray().FirstOrDefault() : img;
        return first.ValueKind switch
        {
            JsonValueKind.String => first.GetString(),
            JsonValueKind.Object => Str(first, "url") ?? Str(first, "contentUrl"),
            _ => null,
        };
    }

    private static JsonElement? FirstObject(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => e,
        JsonValueKind.Array => e.EnumerateArray().FirstOrDefault(x => x.ValueKind == JsonValueKind.Object) is { ValueKind: JsonValueKind.Object } x ? x : null,
        _ => null,
    };

    private static string? Str(JsonElement e, string key)
        => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static decimal? Num(JsonElement e, string key)
    {
        if (!e.TryGetProperty(key, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.Number when v.TryGetDecimal(out var d) => d,
            JsonValueKind.String => ParsePrice(v.GetString()),
            _ => null,
        };
    }

    private static string AvailabilityText(string schema)
    {
        var s = schema[(schema.LastIndexOf('/') + 1)..];
        return s switch
        {
            "InStock" => "in stock",
            "OutOfStock" or "SoldOut" => "not in stock",
            "PreOrder" or "PreSale" => "pre-order",
            "BackOrder" => "on back order",
            "LimitedAvailability" => "few left",
            _ => "",
        };
    }

    /// <summary>Reads "1119.00", "1.119,00", "1,119.00", "€ 1.119,-" and the like.</summary>
    internal static decimal? ParsePrice(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = NumberRegex().Match(text.Replace(" ", "").Replace(" ", ""));
        if (!m.Success) return null;
        var s = m.Value.TrimEnd('.', ',');
        if (m.Value.EndsWith(',')) s = s.Replace(".", ""); // German "1.299,-"
        int lastDot = s.LastIndexOf('.'), lastComma = s.LastIndexOf(',');
        if (lastDot >= 0 && lastComma >= 0)
            s = lastComma > lastDot ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
        else if (lastComma >= 0)
            s = s.Length - lastComma - 1 == 3 || s.Count(c => c == ',') > 1
                ? s.Replace(",", "") // "1,119" = thousands
                : s.Replace(',', '.'); // "1119,00"
        else if (s.Count(c => c == '.') > 1)
            s = s.Replace(".", ""); // "1.119.000"
        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) && d > 0 ? d : null;
    }

    private static string ShopFromHost(Uri uri)
    {
        var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        return host;
    }

    /// <summary>Drops " | Shop" / " - Shop" / " – Shop" style suffixes from page titles.</summary>
    private static string TidyName(string name, string shop)
    {
        var shopWord = shop.Split('.', ' ')[0];
        foreach (var sep in new[] { " | ", " – ", " - ", " :: ", " · " })
        {
            var i = name.LastIndexOf(sep, StringComparison.Ordinal);
            if (i > 0 && name[(i + sep.Length)..].Contains(shopWord, StringComparison.OrdinalIgnoreCase)) name = name[..i].Trim();
        }
        return name;
    }

    /// <summary>"…/Apple-MacBook-Air-13-M5/dp/B0…" → "Apple MacBook Air 13 M5".</summary>
    internal static string? NameFromLink(Uri uri)
    {
        var best = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(seg => Regex.Replace(WebUtility.UrlDecode(seg), @"\.(html?|php|aspx?)$", "", RegexOptions.IgnoreCase))
            .Where(seg => seg.Count(c => c is '-' or '_') >= 2 && seg.Count(char.IsLetter) >= 6)
            .LastOrDefault(); // the product comes after category folders
        if (best is null) return null;
        var words = best.Replace('_', '-').Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !(w.Length >= 6 && w.All(char.IsAsciiDigit))); // drop article numbers
        var text = string.Join(' ', words).Trim();
        if (text.Length == 0) return null;
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string Clean(string s) => Regex.Replace(WebUtility.HtmlDecode(s), @"\s+", " ").Trim();

    private static string? Meta(string html, string property)
    {
        foreach (Match tag in MetaTagRegex().Matches(html))
        {
            var t = tag.Value;
            var key = MetaAttr("property").Match(t) is { Success: true } p ? p.Groups[1].Value
                : MetaAttr("name").Match(t) is { Success: true } n ? n.Groups[1].Value
                : MetaAttr("itemprop").Match(t) is { Success: true } ip ? ip.Groups[1].Value : null;
            if (!string.Equals(key, property, StringComparison.OrdinalIgnoreCase)) continue;
            if (MetaAttr("content").Match(t) is { Success: true } c && c.Groups[1].Value.Trim() is { Length: > 0 } v)
                return WebUtility.HtmlDecode(v);
        }
        return null;
    }

    private static Regex MetaAttr(string name) => new($@"\b{name}\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase);
    private static Regex ItempropRegex(string prop) => new($@"itemprop\s*=\s*[""']{prop}[""'][^>]*?\b(?:content|src)\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase);

    [GeneratedRegex(@"<meta\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex MetaTagRegex();

    [GeneratedRegex(@"<script[^>]*type\s*=\s*[""']application/ld\+json[""'][^>]*>(.*?)</script>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex JsonLdRegex();

    [GeneratedRegex(@"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleRegex();

    [GeneratedRegex(@"\d[\d.,]*")]
    private static partial Regex NumberRegex();
}
