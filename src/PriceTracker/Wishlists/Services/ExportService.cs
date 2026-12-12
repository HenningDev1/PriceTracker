using System.Net;
using System.Text;
using System.Text.Json;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using PriceTracker.Services;
using PriceTracker.Wishlists.Models;
using PriceTracker.Wishlists.ViewModels;

namespace PriceTracker.Wishlists.Services;

public sealed record ExportOptions(bool IncludeImages, bool IncludeLinks, bool IncludeNotes);

/// <summary>Writes a wishlist as PDF, PNG, HTML, Markdown, CSV, TXT or a Wishlist JSON file.</summary>
public static class ExportService
{
    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var s = new string(name.Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim();
        return s.Length == 0 ? "Wishlist" : s;
    }

    public static async Task ExportAsync(WishlistViewModel list, string extension, string path, ExportOptions o)
    {
        switch (extension)
        {
            case "txt": await File.WriteAllTextAsync(path, ToText(list, o), Encoding.UTF8); break;
            case "md": await File.WriteAllTextAsync(path, ToMarkdown(list, o), Encoding.UTF8); break;
            case "csv": await File.WriteAllTextAsync(path, ToCsv(list), new UTF8Encoding(true)); break;
            case "json": await File.WriteAllTextAsync(path, ToJson(list.Model), Encoding.UTF8); break;
            case "html": await File.WriteAllTextAsync(path, await ToHtmlAsync(list, o), Encoding.UTF8); break;
            case "pdf": await ToPdfAsync(list, path, o); break;
            case "png": await Views.ShareCard.SaveAsync(list, path); break;
            default: throw new NotSupportedException(extension);
        }
    }

    // ------------------------------------------------------------------ rows

    /// <summary>A flat view of the list for the exporters: folders followed by their versions.</summary>
    internal sealed record Row(int Depth, EntryViewModel Entry)
    {
        public bool IsFolder => Entry.IsFolder;
        public PriceSnapshot? Price => Entry.EffectivePrice;
    }

    internal static IEnumerable<Row> Rows(WishlistViewModel list)
    {
        foreach (var e in list.Entries)
        {
            yield return new Row(0, e);
            if (e.IsFolder)
                foreach (var c in e.Children) yield return new Row(1, c);
        }
    }

    private static string Shipping(PriceSnapshot p) => p.Shipping switch
    {
        null => "shipping unknown",
        0 => "free shipping",
        var s => "+ " + Money.Format(s.Value) + " shipping",
    };

    private static string Stamp => DateTime.Now.ToString("dd.MM.yyyy HH:mm");

    // ------------------------------------------------------------------ text

    internal static string ToText(WishlistViewModel list, ExportOptions o)
    {
        var sb = new StringBuilder();
        sb.AppendLine(list.Name.ToUpperInvariant());
        if (list.HasDescription) sb.AppendLine(list.Description);
        sb.AppendLine(new string('=', Math.Max(12, list.Name.Length)));
        sb.AppendLine();
        var first = true;
        foreach (var r in Rows(list))
        {
            if (r.Depth == 0 && !first) sb.AppendLine();
            first = false;
            var indent = r.Depth == 0 ? "" : "    ";
            var bullet = r.Entry.Rank > 0 ? $"#{r.Entry.Rank} " + (r.IsFolder ? "▸ " : "") : r.IsFolder ? "▸ " : r.Depth == 0 ? "• " : "– ";
            var prio = r.Entry.Priority > 0 ? " " + r.Entry.PriorityText : "";
            sb.Append(indent).Append(bullet).Append(r.Entry.Name).Append(prio);
            if (r.IsFolder) sb.Append($"  ({r.Entry.FolderCountText})");
            sb.AppendLine();
            if (r.Price is { } p)
                sb.Append(indent).Append("  ").Append(r.IsFolder ? "from " : "").Append(Money.Format(p.Price))
                  .Append(", ").Append(Shipping(p)).Append(" @ ").AppendLine(p.Shop);
            if (o.IncludeLinks && !r.IsFolder && r.Entry.Url is { } url) sb.Append(indent).Append("  ").AppendLine(url);
            if (o.IncludeNotes && r.Entry.HasNote) sb.Append(indent).Append("  Note: ").AppendLine(r.Entry.Note);
        }
        sb.AppendLine();
        sb.AppendLine($"Total: {list.TotalText}  ({list.Entries.Count} items)");
        sb.AppendLine($"Prices from geizhals.{GeizhalsClient.Region}, exported {Stamp} with Price Tracker");
        return sb.ToString();
    }

    internal static string ToMarkdown(WishlistViewModel list, ExportOptions o)
    {
        static string Esc(string s) => s.Replace("|", "\\|").Replace("[", "\\[").Replace("]", "\\]");
        var sb = new StringBuilder();
        sb.AppendLine($"# {list.Name}");
        if (list.HasDescription) sb.AppendLine().AppendLine($"_{list.Description}_");
        sb.AppendLine();
        sb.AppendLine("| | Product | Price | Shipping | Shop |");
        sb.AppendLine("|---|---|---:|---:|---|");
        foreach (var r in Rows(list))
        {
            var name = Esc(r.Entry.Name);
            if (o.IncludeLinks && !r.IsFolder && r.Entry.Url is { } url) name = $"[{name}]({url})";
            if (r.IsFolder) name = $"**📁 {name}** ({r.Entry.FolderCountText})";
            else if (r.Depth == 1) name = "↳ " + name;
            if (o.IncludeNotes && r.Entry.HasNote) name += $"<br><sub>{Esc(r.Entry.Note)}</sub>";
            var prio = (r.Entry.Rank > 0 ? $"**#{r.Entry.Rank}** " : "") + (r.Entry.Priority > 0 ? r.Entry.PriorityText : "");
            var price = r.Price is { } p ? (r.IsFolder ? "from " : "") + Money.Format(p.Price) : "–";
            var ship = r.Price is { } q ? q.Shipping switch { null => "?", 0 => "free", var s => Money.Format(s.Value) } : "";
            var shop = r.Price is { } sp ? (o.IncludeLinks && !string.IsNullOrEmpty(sp.ShopUrl) ? $"[{Esc(sp.Shop)}]({sp.ShopUrl})" : Esc(sp.Shop)) : "";
            sb.AppendLine($"| {prio} | {name} | {price} | {ship} | {shop} |");
        }
        sb.AppendLine();
        sb.AppendLine($"**Total: {list.TotalText}**");
        sb.AppendLine();
        sb.AppendLine($"<sub>Prices from geizhals.{GeizhalsClient.Region} · exported {Stamp} with Price Tracker</sub>");
        return sb.ToString();
    }

    internal static string ToCsv(WishlistViewModel list)
    {
        static string F(string? s) => s is null ? "" : "\"" + s.Replace("\"", "\"\"") + "\"";
        static string N(decimal? d) => d?.ToString("0.00", Money.Culture) ?? "";
        var sb = new StringBuilder();
        // Semicolons + comma decimals open correctly in German Excel
        sb.AppendLine("Rank;Type;Folder;Name;Priority;Price;Shipping;Total;Shop;Availability;Note;Geizhals;Shop link;Updated");
        foreach (var r in Rows(list))
        {
            var p = r.Price;
            var folder = r.Depth == 1 ? r.Entry.Parent?.Name : "";
            sb.AppendJoin(';',
                r.Entry.Rank > 0 ? r.Entry.Rank.ToString() : "",
                r.IsFolder ? "Folder" : "Product", F(folder), F(r.Entry.Name), r.Entry.Priority,
                N(p?.Price), N(p?.Shipping), N(p?.Total), F(p?.Shop), F(p?.Availability), F(r.Entry.Note),
                F(r.IsFolder ? "" : r.Entry.Url), F(p?.ShopUrl), F(p?.Updated.ToString("yyyy-MM-dd HH:mm")));
            sb.AppendLine();
        }
        return sb.ToString();
    }

    internal static string ToJson(Wishlist list)
        => JsonSerializer.Serialize(new WishlistBook { Lists = [list] }, WishStorage.Json);

    public static List<Wishlist> Import(string path)
    {
        var text = File.ReadAllText(path);
        var book = JsonSerializer.Deserialize<WishlistBook>(text, WishStorage.Json);
        if (book?.Lists is not { Count: > 0 })
        {
            var single = JsonSerializer.Deserialize<Wishlist>(text, WishStorage.Json);
            if (single is null || single.Entries.Count == 0 && string.IsNullOrEmpty(single.Name)) throw new InvalidDataException("This isn't a Wishlist file.");
            book = new WishlistBook { Lists = [single] };
        }
        foreach (var l in book.Lists) l.Id = Guid.NewGuid().ToString("N");
        return book.Lists;
    }

    // ------------------------------------------------------------------ html

    internal static async Task<string> ToHtmlAsync(WishlistViewModel list, ExportOptions o)
    {
        static string H(string? s) => WebUtility.HtmlEncode(s ?? "");
        var cover = list.Cover;
        var from = ThemeService.Hex(cover.From);
        var to = ThemeService.Hex(cover.To);
        var accent = ThemeService.Hex(cover.Mid);
        var font = list.TitleStyle.Family?.ToString() ?? "Inter, 'Segoe UI', system-ui";

        var sb = new StringBuilder();
        sb.Append($$$"""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>{{{H(list.Name)}}}</title>
            <style>
            :root{--bg:#f5f5f7;--card:#fff;--text:#1d1d1f;--muted:#6e6e73;--line:#e5e5ea;--accent:{{{accent}}}}
            @media (prefers-color-scheme:dark){:root{--bg:#1c1c1e;--card:#2a2a2d;--text:#f5f5f7;--muted:#a1a1a6;--line:#3a3a3d}}
            *{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--text);font:15px/1.45 Inter,"Segoe UI",system-ui,-apple-system,sans-serif}
            .wrap{max-width:880px;margin:0 auto;padding:32px 16px 48px}
            .cover{position:relative;overflow:hidden;border-radius:24px;padding:36px 32px;color:#fff;background:linear-gradient(135deg,{{{from}}},{{{to}}});box-shadow:0 10px 30px rgba(0,0,0,.12)}
            .cover h1{margin:0;font-family:{{{font}}};font-size:38px;letter-spacing:-.5px;position:relative}
            .cover p{margin:6px 0 0;opacity:.92;position:relative}.cover .total{font-size:15px;margin-top:14px;font-weight:600}
            .cover:before{content:"";position:absolute;inset:0;opacity:.18;background-image:{{{CssPattern(list.Pattern)}}};background-size:22px 22px}
            .items{margin-top:20px;display:flex;flex-direction:column;gap:10px}
            .item{display:flex;gap:16px;align-items:center;background:var(--card);border-radius:16px;padding:14px 18px;box-shadow:0 1px 2px rgba(0,0,0,.06)}
            .item img{width:64px;height:64px;object-fit:contain;border-radius:12px;background:#fff;flex:none}
            .item .main{flex:1;min-width:0}.item .name{font-weight:600;color:var(--text);text-decoration:none}.item a.name:hover{color:var(--accent)}
            .item .meta{color:var(--muted);font-size:13px}.item .note{font-size:13px;margin-top:4px;color:var(--muted);font-style:italic}
            .price{text-align:right;white-space:nowrap}.price b{font-size:18px}.price .ship{color:var(--muted);font-size:12px}.free{color:#28a745!important}
            .folder{flex-direction:column;align-items:stretch;gap:8px}.folder>.head{display:flex;gap:16px;align-items:center}
            .children{border-top:1px solid var(--line);padding-top:6px;display:flex;flex-direction:column;gap:6px}
            .children .item{box-shadow:none;padding:6px 0 6px 10px;border-radius:0;background:none}
            .children .item img{width:44px;height:44px}
            .rank{flex:none;width:30px;height:30px;border-radius:50%;display:grid;place-items:center;font-weight:700;background:var(--line)}
            .rank.r1{background:linear-gradient(135deg,#FFE27A,#F2B01E);color:#2A1F05}.rank.r2{background:linear-gradient(135deg,#F2F3F5,#B8BCC4);color:#2A1F05}.rank.r3{background:linear-gradient(135deg,#F5C49A,#C8814A);color:#2A1F05}
            .prio{color:var(--accent);margin-left:6px}.badge{display:inline-block;background:color-mix(in srgb,var(--accent) 18%,transparent);color:var(--accent);border-radius:99px;padding:1px 8px;font-size:12px;font-weight:600;margin-left:6px}
            footer{margin-top:28px;color:var(--muted);font-size:12px;text-align:center}
            @media (max-width:560px){.item{flex-wrap:wrap}.price{text-align:left}}
            </style></head><body><div class="wrap">
            <div class="cover"><h1>{{{H(list.Name)}}}</h1>
            """);
        if (list.HasDescription) sb.Append($"<p>{H(list.Description)}</p>");
        sb.Append($"<p class=\"total\">{H(list.Summary)}</p></div><div class=\"items\">");

        async Task<string> Img(EntryViewModel e)
        {
            if (!o.IncludeImages) return "";
            var url = e.IsFolder ? e.CheapestChild?.Model.ImageUrl ?? e.Children.FirstOrDefault()?.Model.ImageUrl : e.Model.ImageUrl;
            var png = await ImageCache.GetPngAsync(url);
            return png is null ? "" : $"<img alt=\"\" src=\"data:image/png;base64,{Convert.ToBase64String(png)}\">";
        }

        string Item(EntryViewModel e, string img)
        {
            var p = e.EffectivePrice;
            var name = o.IncludeLinks && !e.IsFolder && p?.ShopUrl is { Length: > 0 } shop
                ? $"<a class=\"name\" href=\"{H(shop)}\">{H(e.Name)}</a>"
                : $"<span class=\"name\">{H(e.Name)}</span>";
            if (e.IsFolder) name += $"<span class=\"badge\">{e.FolderCountText}</span>";
            var prio = e.Priority > 0 ? $"<span class=\"prio\">{e.PriorityText}</span>" : "";
            var rank = e.Rank > 0 ? $"<span class=\"rank r{Math.Min(e.Rank, 4)}\">{e.Rank}</span>" : "";
            var meta = p is null ? "" : $"{H(p.Shop)}{(p.Availability.Length > 0 ? " · " + H(p.Availability) : "")}";
            if (o.IncludeLinks && !e.IsFolder && e.Url is { } gh) meta += $" · <a href=\"{H(gh)}\">Geizhals</a>";
            var note = o.IncludeNotes && e.HasNote ? $"<div class=\"note\">{H(e.Note)}</div>" : "";
            var price = p is null ? "<div class=\"price\">–</div>"
                : $"<div class=\"price\">{(e.IsFolder ? "<span class=\"ship\">from </span>" : "")}<b>{Money.Format(p.Price)}</b><div class=\"ship{(p.Shipping == 0 ? " free" : "")}\">{H(Shipping(p))}</div></div>";
            return $"{rank}{img}<div class=\"main\">{name}{prio}<div class=\"meta\">{meta}</div>{note}</div>{price}";
        }

        foreach (var e in list.Entries)
        {
            if (!e.IsFolder)
            {
                sb.Append($"<div class=\"item\">{Item(e, await Img(e))}</div>");
                continue;
            }
            sb.Append($"<div class=\"item folder\"><div class=\"head\">{Item(e, await Img(e))}</div><div class=\"children\">");
            foreach (var c in e.Children) sb.Append($"<div class=\"item\">{Item(c, await Img(c))}</div>");
            sb.Append("</div></div>");
        }
        sb.Append($"</div><footer>Prices from geizhals.{GeizhalsClient.Region} · exported {Stamp} with Price Tracker · prices may have changed since</footer></div></body></html>");
        return sb.ToString();
    }

    private static string CssPattern(string pattern) => pattern switch
    {
        "Dots" => "radial-gradient(#fff 2px,transparent 2.5px)",
        "Grid" => "linear-gradient(#fff 1px,transparent 1px),linear-gradient(90deg,#fff 1px,transparent 1px)",
        "Stripes" => "repeating-linear-gradient(45deg,#fff 0 5px,transparent 5px 22px)",
        "Waves" => "radial-gradient(circle at 50% 120%,transparent 10px,#fff 11px,transparent 12px)",
        "Confetti" => "radial-gradient(#fff 1.5px,transparent 2px),radial-gradient(#fff 1px,transparent 1.5px)",
        "Stars" or "Hearts" => "radial-gradient(#fff 3px,transparent 3.5px)",
        _ => "none",
    };

    // ------------------------------------------------------------------ pdf

    private static bool _pdfReady;

    /// <summary>QuestPDF only uses fonts it is given: register the Inter font that ships with the app.</summary>
    private static void PreparePdfFonts()
    {
        if (_pdfReady) return;
        _pdfReady = true;
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.UseSystemFonts = true;               // for the decorative title fonts (Georgia, Segoe Print …)
        QuestPDF.Settings.ThrowOnMissingFontFamilies = false;  // never fail an export over a missing font
        try
        {
            foreach (var asset in Avalonia.Platform.AssetLoader.GetAssets(new Uri("avares://Avalonia.Fonts.Inter/Assets"), null))
            {
                if (!asset.AbsolutePath.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)) continue;
                using var stream = Avalonia.Platform.AssetLoader.Open(asset);
                QuestPDF.Drawing.FontManager.RegisterFontFromStream(stream);
            }
        }
        catch { /* falls back to system fonts */ }
    }

    private static async Task ToPdfAsync(WishlistViewModel list, string path, ExportOptions o)
    {
        PreparePdfFonts();

        // Load pictures up front (UI thread), then lay out the document in the background
        var images = new Dictionary<EntryViewModel, byte[]>();
        if (o.IncludeImages)
            foreach (var r in Rows(list))
            {
                var url = r.IsFolder ? r.Entry.CheapestChild?.Model.ImageUrl : r.Entry.Model.ImageUrl;
                if (await ImageCache.GetPngAsync(url) is { } png) images[r.Entry] = png;
            }

        var rows = Rows(list).ToList();
        var cover = list.Cover;
        var from = ThemeService.Hex(cover.From);
        var mid = ThemeService.Hex(cover.Mid);
        var name = list.Name;
        var description = list.Description;
        var summary = list.Summary;
        var titleFont = list.TitleStyle.Family?.FamilyNames.FirstOrDefault();

        await Task.Run(() => Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(t => t.FontSize(10).FontColor("#1d1d1f").FontFamily("Inter", "Segoe UI", "Arial"));

            page.Header().PaddingBottom(14).Element(header =>
            {
                header.Background(from).Border(0).CornerRadius(14).Padding(22).Column(col =>
                {
                    var title = col.Item().Text(name).FontSize(26).Bold().FontColor("#FFFFFF");
                    if (titleFont is not null) title.FontFamily(titleFont, "Inter");
                    if (!string.IsNullOrWhiteSpace(description))
                        col.Item().PaddingTop(2).Text(description).FontSize(11).FontColor("#FFFFFF");
                    col.Item().PaddingTop(8).Text(summary).FontSize(11).SemiBold().FontColor("#FFFFFF");
                });
            });

            page.Content().Column(col =>
            {
                col.Spacing(6);
                foreach (var r in rows)
                {
                    var e = r.Entry;
                    var p = r.Price;
                    col.Item().PaddingLeft(r.Depth * 26).Element(box =>
                    {
                        var styled = r.Depth == 0
                            ? box.Background(r.IsFolder ? "#F7F7FA" : "#FFFFFF").Border(1).BorderColor("#E5E5EA").CornerRadius(10).Padding(10)
                            : box.BorderLeft(2).BorderColor(mid).PaddingLeft(10).PaddingVertical(4);
                        styled.Row(row =>
                        {
                            row.Spacing(12);
                            if (images.TryGetValue(e, out var png))
                                row.ConstantItem(r.Depth == 0 ? 46 : 34).Height(r.Depth == 0 ? 46 : 34).Image(png).FitArea();
                            row.RelativeItem().Column(c =>
                            {
                                c.Item().Text(t =>
                                {
                                    var link = o.IncludeLinks && !r.IsFolder ? p?.ShopUrl ?? e.Url : null;
                                    if (e.Rank > 0) t.Span($"#{e.Rank}  ").Bold().FontColor(mid).FontSize(r.Depth == 0 ? 11 : 10);
                                    var span = link is { Length: > 0 } ? t.Hyperlink((r.IsFolder ? "▸ " : "") + e.Name, link) : t.Span((r.IsFolder ? "▸ " : "") + e.Name);
                                    span.SemiBold().FontSize(r.Depth == 0 ? 11 : 10);
                                    if (e.Priority > 0) t.Span("  " + e.PriorityText).FontColor(mid);
                                    if (r.IsFolder) t.Span("  " + e.FolderCountText).FontColor("#6e6e73");
                                });
                                if (p is not null)
                                    c.Item().Text($"{p.Shop}{(p.Availability.Length > 0 ? " · " + p.Availability : "")}").FontSize(8.5f).FontColor("#6e6e73");
                                if (o.IncludeNotes && e.HasNote)
                                    c.Item().Text(e.Note).FontSize(8.5f).Italic().FontColor("#6e6e73");
                            });
                            row.ConstantItem(110).AlignRight().Column(c =>
                            {
                                if (p is null) { c.Item().AlignRight().Text("–"); return; }
                                c.Item().AlignRight().Text(t =>
                                {
                                    if (r.IsFolder) t.Span("from ").FontSize(8).FontColor("#6e6e73");
                                    t.Span(Money.Format(p.Price)).Bold().FontSize(12);
                                });
                                c.Item().AlignRight().Text(Shipping(p)).FontSize(8).FontColor(p.Shipping == 0 ? "#1f9d3a" : "#6e6e73");
                            });
                        });
                    });
                }
            });

            page.Footer().PaddingTop(10).Row(row =>
            {
                row.RelativeItem().Text($"Prices from geizhals.{GeizhalsClient.Region} · exported {Stamp} with Price Tracker").FontSize(8).FontColor("#8e8e93");
                row.ConstantItem(60).AlignRight().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontSize(8).FontColor("#8e8e93"));
                    t.CurrentPageNumber();
                    t.Span(" / ");
                    t.TotalPages();
                });
            });
        })).GeneratePdf(path));
    }
}
