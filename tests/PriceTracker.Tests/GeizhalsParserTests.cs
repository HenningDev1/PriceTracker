using PriceTracker.Wishlists.Services;
using Xunit;

namespace PriceTracker.Tests;

/// <summary>Parser tests against small hand-written snippets shaped like Geizhals pages.</summary>
public sealed class GeizhalsParserTests
{
    private const string ProductHtml = """
        <html><head>
        <meta property="og:title" content="Garmin Fenix 8 47mm ab €&#xa0;499,00 (2026) | Preisvergleich Geizhals Deutschland">
        <meta property='og:image' content='https://gzhls.at/pix/55/b7/55b7fc09dae16f74-n.webp?ogircp'>
        </head><body>
        <script>openDialog(event, 'feedback', { productName: 'Garmin Fenix 8 47mm slate grey/black (010-02904-00)', });</script>
        <div
        class="offer offer--available offer--odd"
        id="offer-index-0"
        >
        <div class="offer__price offer-cell">
        <span class="gh_price">€ 529,00</span> <a
        href="https://geizhals.de/redir/AAA111"
        class="offer_bt"
        data-merchant-name="expert TechnoMarkt"
        >zum Angebot</a></div>
        <div class="offer__delivery-time">sofort versandfertig </div>
        <div class="offer__delivery-payment">Vorkasse, PayPal <span class='gh_extracost'>€ 6,95</span>.<br><br> </div>
        </div>
        <div
        class="offer offer--available"
        id="offer-index-1"
        >
        <span class="gh_price">€ 531,00</span>
        <a href="https://geizhals.de/redir/BBB222" class="offer_bt" data-merchant-name="Cosse &amp; Co">x</a>
        <div class="offer__delivery-time">Lieferung in 2-3 Werktagen </div>
        <div class="offer__delivery-payment">PayPal<br><font color=red><b>GRATISVERSAND</b></font>.<br></div>
        </div>
        <div
        class="offer offer--unavailable"
        id="offer-index-2"
        >
        <span class="gh_price">€ 1.099,00</span>
        <a href="https://geizhals.de/redir/CCC333" class="offer_bt" data-merchant-name="Slow Shop">x</a>
        <div class="offer__delivery-payment">Kreditkarte</div>
        </div>
        </body></html>
        """;

    [Fact]
    public void Parses_name_image_and_offers()
    {
        var p = GeizhalsClient.ParseProduct("3282190", ProductHtml, "https://geizhals.de/garmin-fenix-8-a3282190.html");
        Assert.Equal("Garmin Fenix 8 47mm slate grey/black (010-02904-00)", p.Name);
        Assert.Equal("https://gzhls.at/pix/55/b7/55b7fc09dae16f74-m.webp", p.ImageUrl);
        Assert.Equal(3, p.Offers.Count);

        var a = p.Offers[0];
        Assert.Equal(529.00m, a.Price);
        Assert.Equal(6.95m, a.Shipping);
        Assert.Equal("expert TechnoMarkt", a.Shop);
        Assert.Equal("https://geizhals.de/redir/AAA111", a.ShopUrl);
        Assert.Equal("sofort versandfertig", a.Availability);
        Assert.True(a.Available);

        Assert.Equal(0m, p.Offers[1].Shipping);
        Assert.Equal("Cosse & Co", p.Offers[1].Shop);
        Assert.Null(p.Offers[2].Shipping);
        Assert.Equal(1099.00m, p.Offers[2].Price);
        Assert.False(p.Offers[2].Available);
    }

    [Fact]
    public void Cheapest_respects_shipping_setting()
    {
        var p = GeizhalsClient.ParseProduct("1", ProductHtml, "https://geizhals.de/x-a1.html");
        // 529 + 6.95 shipping = 535.95 vs. 531 with free shipping
        Assert.Equal("Cosse & Co", p.Cheapest(includeShipping: true)!.Shop);
        Assert.Equal("expert TechnoMarkt", p.Cheapest(includeShipping: false)!.Shop);
    }

    [Fact]
    public void Parses_search_results()
    {
        const string json = """
            [["v151079.html","Zotac GeForce <b>RTX 4070</b> Ti <b>SUPER</b>","https://gzhls.at/pix/d4/a0/d4a0b3f56b37749b-t.webp","is_variant",3103639],
             ["3103639","Zotac Gaming GeForce <b>RTX 4070</b> Ti &amp; more","https://gzhls.at/pix/d4/a0/d4a0b3f56b37749b-t.webp",null,"3103639"],
             ["./?cat=gra16_512","Hardware > Grafikkarten > PCIe"],["",""],
             ["./?fs=rtx%204070","<b>rtx 4070</b>"]]
            """;
        var hits = GeizhalsClient.ParseSearch(json);
        Assert.Equal(2, hits.Count);
        Assert.Equal(new SearchHit(SearchHitKind.Variant, "151079", "Zotac GeForce RTX 4070 Ti SUPER", "https://gzhls.at/pix/d4/a0/d4a0b3f56b37749b-m.webp"), hits[0]);
        Assert.Equal(SearchHitKind.Product, hits[1].Kind);
        Assert.Equal("3103639", hits[1].Id);
        Assert.Equal("Zotac Gaming GeForce RTX 4070 Ti & more", hits[1].Name);
    }

    [Fact]
    public void Parses_variant_pages()
    {
        const string html = """
            <meta property="og:title" content="GIGABYTE RTX 4070 SUPER ab €&#xa0;1129,99 (2026) | Preisvergleich Geizhals Deutschland">
            <article class="galleryview__item card"><a href="x"><img
            src="https://gzhls.at/pix/26/c7/26c778753b5d2d3c-m.webp"
            alt="GIGABYTE GeForce RTX 4070 SUPER Windforce OC 12G"
            title="GIGABYTE GeForce RTX 4070 SUPER Windforce OC 12G"
            class="galleryview__image"
            ></a>
            <h3 class="galleryview__name"><a
            href="gigabyte-windforce-a3097423.html"
            class="galleryview__name-link"
            title="Windforce OC 12G"
            >x</a></h3><span class="gh_price">€ 2016,84</span></article>
            <article class="galleryview__item card"><h3><a
            href="gigabyte-aero-a3097431.html"
            class="galleryview__name-link"
            title="(Switch 2)"
            >x</a></h3><span class="gh_price">€ 1129,99</span></article>
            """;
        var v = GeizhalsClient.ParseVariant("150475", html, "https://geizhals.de/gigabyte-rtx-4070-super-v150475.html");
        Assert.Equal("GIGABYTE RTX 4070 SUPER", v.Name);
        Assert.Equal(2, v.Products.Count);
        Assert.Equal("3097423", v.Products[0].Id);
        Assert.Equal("https://geizhals.de/gigabyte-windforce-a3097423.html", v.Products[0].Url);
        Assert.Equal("https://gzhls.at/pix/26/c7/26c778753b5d2d3c-m.webp", v.Products[0].ImageUrl);
        Assert.Equal(1129.99m, v.Products[1].FromPrice);
        // Geizhals shows only the version suffix in the link: the full name comes from the picture,
        // or the group name is put in front when there is no picture
        Assert.Equal("GIGABYTE GeForce RTX 4070 SUPER Windforce OC 12G", v.Products[0].Name);
        Assert.Equal("GIGABYTE RTX 4070 SUPER (Switch 2)", v.Products[1].Name);
    }

    [Theory]
    [InlineData("€ 499,00", 499.00)]
    [InlineData("€&#xa0;1.129,99", 1129.99)]
    [InlineData("€ 4748,54", 4748.54)]
    [InlineData("€ 12,-", 12)]
    public void Parses_german_prices(string text, double expected)
        => Assert.Equal((decimal)expected, GeizhalsClient.ParsePrice(text));
}
