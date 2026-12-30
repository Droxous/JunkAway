namespace JunkAway.Core.Tests;

public class PluginCallsTests
{
    [Fact]
    public void SellsWhenEverythingIsReady()
    {
        Assert.Equal(SellAnswer.Started, PluginCalls.Decide(needsPlayer: false, isRunning: false, canSell: true, isReady: true, hasItems: true));
        Assert.Equal(SellAnswer.NothingToSell, PluginCalls.Decide(needsPlayer: false, isRunning: false, canSell: true, isReady: true, hasItems: false));
    }

    [Fact]
    public void WaitsForPricesBeforeSayingThatThereIsNothing()
    {
        Assert.Equal(SellAnswer.NotReady, PluginCalls.Decide(needsPlayer: false, isRunning: false, canSell: true, isReady: false, hasItems: false));
        Assert.Equal(SellAnswer.NotReady, PluginCalls.Decide(needsPlayer: false, isRunning: false, canSell: true, isReady: false, hasItems: true));
    }

    [Fact]
    public void WithoutThePriceServiceNothingToSellIsNotTheAnswer()
    {
        Assert.True(PluginCalls.IsReady(hasPrices: true, hasError: false, hasItems: false));
        Assert.True(PluginCalls.IsReady(hasPrices: false, hasError: true, hasItems: true));
        Assert.False(PluginCalls.IsReady(hasPrices: false, hasError: true, hasItems: false));
        Assert.False(PluginCalls.IsReady(hasPrices: false, hasError: false, hasItems: true));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void NeverSellsPastThePlayer(bool isRunning, bool canSell) =>
        Assert.Equal(SellAnswer.NeedsPlayer, PluginCalls.Decide(needsPlayer: true, isRunning, canSell, isReady: true, hasItems: true));

    [Fact]
    public void LeavesARunAlone() =>
        Assert.Equal(SellAnswer.Busy, PluginCalls.Decide(needsPlayer: false, isRunning: true, canSell: true, isReady: true, hasItems: true));

    [Fact]
    public void NeedsAnOpenShop() =>
        Assert.Equal(SellAnswer.NotPossible, PluginCalls.Decide(needsPlayer: false, isRunning: false, canSell: false, isReady: false, hasItems: true));

    [Fact]
    public void NumbersStayTheSame()
    {
        Assert.Equal([0, 1, 2, 3, 4, 5], Enum.GetValues<SellAnswer>().Select(x => (int)x));
        Assert.Equal([0, 1, 3, 4, 5], Enum.GetValues<SaleState>().Select(x => (int)x));
    }
}
