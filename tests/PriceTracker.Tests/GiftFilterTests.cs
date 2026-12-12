using PriceTracker.Services;
using Xunit;

namespace PriceTracker.Tests;

public class GiftFilterTests
{
    [Theory]
    [InlineData("Satisfactory EN EU Steam Gift - GAMIVO", true)]
    [InlineData("Satisfactory (PC) - Steam Gift - GLOBAL - G2A", true)]
    [InlineData("Satisfactory Altergift - Eneba", true)]
    [InlineData("Satisfactory AlterGift EU", true)]
    [InlineData("Satisfactory Steam CD Key - K4G.com", false)]
    [InlineData("Satisfactory (Europe) (PC) - Steam - Digital Key - Driffle", false)]
    public void Detects_gifts(string title, bool gift) =>
        Assert.Equal(gift, new GgDealsService.KeyOffer(title, "Shop", 10m, null).IsGift);
}
