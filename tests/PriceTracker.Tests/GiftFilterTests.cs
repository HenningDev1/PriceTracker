using PriceTracker.Services;
using Xunit;

namespace PriceTracker.Tests;

public class GiftFilterTests
{
    [Theory]
    [InlineData("Satisfactory EN EU Steam Gift - GAMIVO", false)]
    [InlineData("Satisfactory (PC) - Steam Gift - GLOBAL - G2A", false)]
    [InlineData("Satisfactory Alter-Gift TR", true)]
    [InlineData("Satisfactory Altergift - Eneba", true)]
    [InlineData("Satisfactory AlterGift EU", true)]
    [InlineData("Satisfactory Steam CD Key - K4G.com", false)]
    [InlineData("Satisfactory (Europe) (PC) - Steam - Digital Key - Driffle", false)]
    public void Detects_altergifts(string title, bool gift) =>
        Assert.Equal(gift, new GgDealsService.KeyOffer(title, "Shop", 10m, null).IsAlterGift);
}
