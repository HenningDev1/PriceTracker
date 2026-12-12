using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using PriceTracker.Models;

namespace PriceTracker.Services;

public sealed class GhSearchHit
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("img")] public string? Image { get; set; }
    [JsonPropertyName("price")] public string? PriceText { get; set; }
    [JsonPropertyName("offers")] public string? Offers { get; set; }
    [JsonPropertyName("variants")] public bool Variants { get; set; }
    [JsonIgnore] public decimal? Price => Http.ParsePrice(PriceText);
}

public sealed class GhProduct
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("img")] public string? Image { get; set; }
    [JsonPropertyName("prices")] public List<GhOffer> Offers { get; set; } = new();
    [JsonPropertyName("from")] public string? FromText { get; set; }
    [JsonPropertyName("used")] public GhUsed? Used { get; set; }
}

public sealed class GhOffer
{
    [JsonPropertyName("p")] public string? PriceText { get; set; }
    [JsonPropertyName("shop")] public string? Shop { get; set; }
    [JsonIgnore] public decimal? Price => Http.ParsePrice(PriceText);
}

public sealed class GhUsed
{
    [JsonPropertyName("p")] public string? PriceText { get; set; }
    [JsonPropertyName("label")] public string? Label { get; set; }
    [JsonPropertyName("url")] public string? Url { get; set; }
    [JsonIgnore] public decimal? Price => Http.ParsePrice(PriceText);
}

/// Geizhals search and product pages, read through the embedded browser (Geizhals blocks plain HTTP clients).
public static class GeizhalsService
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static string SearchUrl(string domain, string query) =>
        $"https://{domain}/?fs={Uri.EscapeDataString(query)}&hloc={(domain.EndsWith(".at") ? "at" : "de")}";

    private const string SearchScript = """
        (() => {
          const out = [];
          const seen = new Set();
          for (const art of document.querySelectorAll('article, .productlist__product, .listview__item')) {
            const links = [...art.querySelectorAll('a[href]')].filter(a => /-[av]\d+\.html/.test(a.href));
            if (!links.length) continue;
            const nameLink = art.querySelector('[class*="name-link"], [class*="__name"] a, h3 a') || links[0];
            const url = nameLink.href.split('#')[0].split('?')[0];
            if (seen.has(url)) continue;
            seen.add(url);
            const img = art.querySelector('img');
            const price = art.querySelector('.price, .gh_price, [class*="price"] .price');
            const offers = art.querySelector('[class*="offercount"]');
            out.push({
              name: (nameLink.getAttribute('title') || nameLink.textContent || '').trim().replace(/\s+/g, ' '),
              url,
              img: img ? (img.currentSrc || img.src) : null,
              price: price ? price.textContent.trim() : null,
              offers: offers ? offers.textContent.trim().replace(/\s+/g, ' ') : null,
              variants: /-v\d+\.html/.test(url)
            });
          }
          return JSON.stringify(out.slice(0, 36));
        })()
        """;

    private const string ProductScript = """
        (() => {
          const og = (p) => document.querySelector(`meta[property="${p}"]`)?.content || null;
          let title = og('og:title') || document.title || '';
          let name = title.split(/\s+ab\s+€/)[0].split(' | ')[0].trim();
          const from = (document.title.match(/ab\s+€\s*[\d.,]+/) || [null])[0];
          const prices = [];
          for (const o of document.querySelectorAll('.offer')) {
            const p = o.querySelector('.gh_price');
            if (!p) continue;
            const shop = o.querySelector('[data-merchant-name]')?.getAttribute('data-merchant-name')
                      || o.querySelector('.offer__merchant a, .merchant__logo-caption')?.textContent?.trim() || null;
            prices.push({ p: p.textContent.trim(), shop });
          }
          // Refurbished / used offers are listed in Geizhals' "Refurbished" box.
          const norm = (s) => (s || '').toLowerCase().replace(/[^a-z0-9]+/g, ' ').trim();
          const want = norm(name);
          let used = null;
          for (const li of document.querySelectorAll('.toplist__listitem')) {
            const link = li.querySelector('.toplist__text .toplist__link');
            if (!link) continue;
            const n = norm(link.childNodes[0]?.textContent || link.textContent);
            if (!n || !(n === want || want.startsWith(n) || n.startsWith(want))) continue;
            const p = li.querySelector('.gh_price');
            if (!p) continue;
            const label = li.querySelector('.toplist__link--secondary .notrans')?.textContent?.trim() || 'Refurbished';
            const cand = { p: p.textContent.trim(), label, url: link.href };
            const val = (s) => parseFloat(s.replace(/[^\d,]/g, '').replace(',', '.'));
            if (!used || val(cand.p) < val(used.p)) used = cand;
          }
          return JSON.stringify({ name, img: og('og:image'), prices, from, used });
        })()
        """;

    public static async Task<List<GhSearchHit>> SearchAsync(string domain, string query, CancellationToken ct = default)
    {
        var json = await BrowserFetcher.Instance.RunAsync(SearchUrl(domain, query), SearchScript, ct);
        if (json == null) return new();
        return JsonSerializer.Deserialize<List<GhSearchHit>>(json, Json) ?? new();
    }

    /// Geizhals' own price chart data: daily best price for every day it has recorded (years back).
    /// Requested from the product page exactly like the page's own chart does.
    private const string HistoryExpression = """
        (async () => {
          const m = location.pathname.match(/-a(\d+)\.html/);
          if (!m) return null;
          const loc = (window._gh && _gh.static && _gh.static.loc) || 'de';
          const r = await fetch('/api/gh0/price_history', {
            method: 'POST', headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ id: [Number(m[1])], params: { days: 9999, loc } })
          });
          if (!r.ok) return null;
          return JSON.stringify((await r.json()).response || []);
        })()
        """;

    /// Geizhals' long-term daily best-price history of one product (read through the built-in browser).
    /// Null when the browser isn't available or the page didn't answer.
    public static async Task<List<PricePoint>?> GetHistoryAsync(string productUrl, CancellationToken ct = default)
    {
        if (!BrowserFetcher.IsAvailable) return null;
        var (_, hist) = await BrowserFetcher.Instance.RunWithFollowUpAsync(productUrl, "'ok'", HistoryExpression, ct);
        return hist == null ? null : ParseHistory(hist);
    }

    /// The page's whole HTML as the browser sees it – used when Geizhals refuses a plain HTTP request.
    public static Task<string?> GetHtmlAsync(string url, CancellationToken ct = default) =>
        BrowserFetcher.Instance.RunAsync(url, "document.documentElement.outerHTML", ct);

    public static async Task<GhProduct?> GetProductAsync(string url, CancellationToken ct = default) =>
        (await GetProductWithHistoryAsync(url, includeHistory: false, ct)).Product;

    public static async Task<(GhProduct? Product, List<PricePoint>? History)> GetProductWithHistoryAsync(string url, bool includeHistory, CancellationToken ct = default)
    {
        string? json, hist = null;
        if (includeHistory)
            (json, hist) = await BrowserFetcher.Instance.RunWithFollowUpAsync(url, ProductScript, HistoryExpression, ct);
        else
            json = await BrowserFetcher.Instance.RunAsync(url, ProductScript, ct);
        var product = json == null ? null : JsonSerializer.Deserialize<GhProduct>(json, Json);
        return (product, hist == null ? null : ParseHistory(hist));
    }

    /// [[epochMs, price, n], …] daily → only the days where the price changed (plus the last day).
    public static List<PricePoint> ParseHistory(string json)
    {
        var result = new List<PricePoint>();
        try
        {
            var rows = JsonNode.Parse(json)?.AsArray();
            if (rows == null) return result;
            PricePoint? last = null;
            foreach (var row in rows)
            {
                if (row is not JsonArray a || a.Count < 2 || a[0] is null || a[1] is null) continue;
                var time = DateTimeOffset.FromUnixTimeMilliseconds((long)a[0]!.GetValue<double>()).LocalDateTime;
                decimal price = (decimal)a[1]!.GetValue<double>();
                if (price <= 0) continue;
                var point = new PricePoint { Time = time, A = Math.Round(price, 2) };
                if (last == null || last.A != point.A) result.Add(point);
                last = point;
            }
            if (last != null && (result.Count == 0 || result[^1].Time != last.Time)) result.Add(last);
        }
        catch { /* format changed – ignore, own history still works */ }
        return result;
    }
}
