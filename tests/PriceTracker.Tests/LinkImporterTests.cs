using PriceTracker.Wishlists.Services;
using Xunit;

namespace PriceTracker.Tests;

/// <summary>Product import from links to other shops (offline, with page snippets).</summary>
public sealed class LinkImporterTests
{
    [Fact]
    public void Reads_schema_org_product_data()
    {
        const string html = """
            <html><head><title>Garmin fenix 8 | ALTERNATE</title>
            <meta property="og:site_name" content="ALTERNATE">
            <script type="application/ld+json">
            {"@context":"https://schema.org","@graph":[{"@type":"BreadcrumbList"},
             {"@type":"Product","name":"fēnix 8 - 47 mm, AMOLED","brand":{"@type":"Brand","name":"Garmin"},
              "image":["/p/600x600/fenix.jpg"],
              "offers":{"@type":"Offer","price":"626.00","priceCurrency":"EUR","availability":"https://schema.org/InStock",
                "shippingDetails":{"@type":"OfferShippingDetails","shippingRate":{"@type":"MonetaryAmount","value":7.99}}}}]}
            </script></head></html>
            """;
        var p = LinkImporter.Parse(html, "https://www.alternate.de/Garmin/fenix-8/html/product/100150896");
        Assert.True(p.IsShopLink);
        Assert.Equal("Garmin fēnix 8 - 47 mm, AMOLED", p.Name);
        Assert.Equal("https://www.alternate.de/p/600x600/fenix.jpg", p.ImageUrl);
        var offer = Assert.Single(p.Offers);
        Assert.Equal(626m, offer.Price);
        Assert.Equal(7.99m, offer.Shipping);
        Assert.Equal("ALTERNATE", offer.Shop);
        Assert.Equal("in stock", offer.Availability);
        Assert.Equal("https://www.alternate.de/Garmin/fenix-8/html/product/100150896", offer.ShopUrl);
    }

    [Fact]
    public void Falls_back_to_meta_tags()
    {
        const string html = """
            <html><head><title>Ignored</title>
            <meta content="Cozy Sofa 3-Sitzer" property="og:title" />
            <meta property="og:image"
                  content="https://cdn.example.com/sofa.webp" />
            <meta property="product:price:amount" content="1.299,00">
            </head></html>
            """;
        var p = LinkImporter.Parse(html, "https://www.moebel-example.de/sofa-123");
        Assert.Equal("Cozy Sofa 3-Sitzer", p.Name);
        Assert.Equal("https://cdn.example.com/sofa.webp", p.ImageUrl);
        Assert.Equal(1299m, Assert.Single(p.Offers).Price);
        Assert.Equal("moebel-example.de", p.Offers[0].Shop);
    }

    [Fact]
    public void Page_title_loses_the_shop_suffix()
    {
        var p = LinkImporter.Parse("<title>Lego Technic Bagger – Spielwaren Müller</title><meta property=\"og:site_name\" content=\"Müller\">",
            "https://www.mueller.de/p/lego-technic-bagger/");
        Assert.Equal("Lego Technic Bagger", p.Name);
        Assert.Empty(p.Offers);
    }

    [Fact]
    public void Blocked_shops_still_give_a_name_from_the_link()
    {
        Assert.Equal("Apple MacBook Air Laptop 13 Zoll", LinkImporter.NameFromLink(new Uri("https://www.amazon.de/Apple-MacBook-Air-Laptop-13-Zoll/dp/B0DZDDQ429")));
        Assert.Equal("Garmin Fenix 8", LinkImporter.NameFromLink(new Uri("https://www.proshop.de/Smartwatches-Pulsuhren-Sportuhren/Garmin-Fenix-8/3337072")));
        Assert.Null(LinkImporter.NameFromLink(new Uri("https://shop.example.com/p/12345")));
    }

    [Theory]
    [InlineData("1119.00", "1119")]
    [InlineData("1.119,00", "1119")]
    [InlineData("1,119.99", "1119.99")]
    [InlineData("49,99 €", "49.99")]
    [InlineData("€ 1.299,-", "1299")]
    [InlineData("1,299", "1299")]
    [InlineData("626", "626")]
    public void Prices_in_any_notation(string text, string expected)
        => Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), LinkImporter.ParsePrice(text));

    [Theory]
    [InlineData("https://www.ikea.com/de/de/p/billy-00263850/", true)]
    [InlineData("www.otto.de/p/some-product-123/", true)]
    [InlineData("https://geizhals.de/foo-a123.html", false)]
    [InlineData("rtx 4070 super", false)]
    [InlineData("ftp://example.com/file", false)]
    public void Recognises_shop_links(string text, bool isLink)
        => Assert.Equal(isLink, LinkImporter.AsShopLink(text) is not null);
}
