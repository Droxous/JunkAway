using static JunkAway.Core.Tests.TestData;

namespace JunkAway.Core.Tests;

public class MarketTests
{
    private static MarketQuote Odd(double average, double listing, double elsewhere, double sales = 5) =>
        Quote() with { Nq = new QualityQuote(listing, average, null, sales, null, elsewhere) };

    [Fact]
    public void OneCheapSaleDoesNotMakeAnItemWorthless()
    {
        Assert.Equal(CleanupAction.Keep, Advisor.Evaluate(Gear(), Odd(1000, 200_000, 180_000, sales: 0.01), new CleanupSettings(), Context()).Action);
        Assert.Equal(199_999, this.Price(Odd(1000, 200_000, 180_000)));

        // Sales that fit the prices elsewhere still count.
        Assert.Equal(2000, this.Price(Odd(1000, 200_000, 1200)));
    }

    private readonly MarketSettings settings = new();

    // Shortened from a real response for Iron Ingot and an item without home world listings.
    private const string Response = """
        {"results":[{"itemId":5057,"nq":{"minListing":{"world":{"price":270},"dc":{"price":99,"worldId":65}},"recentPurchase":{"world":{"price":201,"timestamp":1798513613000}},"averageSalePrice":{"world":{"price":111.66771488469601}},"dailySaleVelocity":{"world":{"quantity":243.433053651277}}},"hq":{"minListing":{"world":{"price":699}},"recentPurchase":{},"averageSalePrice":{},"dailySaleVelocity":{}},"worldUploadTimes":[{"worldId":65,"timestamp":1},{"worldId":73,"timestamp":1798566273824}]},
        {"itemId":44162,"nq":{"minListing":{"dc":{"price":1500,"worldId":99}},"recentPurchase":{},"averageSalePrice":{"dc":{"price":695}},"dailySaleVelocity":{}},"hq":{},"worldUploadTimes":[]}],"failedItems":[]}
        """;

    [Fact]
    public void ParsesAggregatedResponse()
    {
        var quotes = UniversalisParser.ParseAggregated(Response, 73);
        Assert.Equal(2, quotes.Count);
        Assert.Equal(270, quotes[0].Nq.MinListing);
        Assert.Equal(99, quotes[0].Nq.DataCenterMinListing);
        Assert.Equal(699, quotes[0].Hq.MinListing);
        Assert.Null(quotes[0].Hq.AverageSale);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1798566273824), quotes[0].UploadedAt);
        Assert.Null(quotes[1].Nq.MinListing);
        Assert.Null(quotes[1].UploadedAt);
    }

    private int? Price(MarketQuote quote, bool hq = false) => PriceAdvisor.Suggest(Item(hq: hq, vendor: 10), quote, this.settings)?.UnitPrice;

    [Fact]
    public void UndercutsByGilPercentOrMatches()
    {
        Assert.Equal(999, this.Price(Quote(min: 1000, average: 1000)));
        this.settings.UndercutMode = UndercutMode.Percent;
        this.settings.UndercutPercent = 10;
        Assert.Equal(900, this.Price(Quote(min: 1000, average: 1000)));
        this.settings.UndercutMode = UndercutMode.Match;
        Assert.Equal(1000, this.Price(Quote(min: 1000, average: 1000)));
    }

    [Fact]
    public void IgnoresBaitAndCapsFantasyPrices()
    {
        Assert.Equal(1000, this.Price(Quote(min: 5, average: 1000)));
        Assert.Equal(2000, this.Price(Quote(min: 1_000_000, average: 1000)));
    }

    [Fact]
    public void FallsBackToAverageAndGivesUpWithoutData()
    {
        Assert.Equal(1000, this.Price(Quote(average: 1000)));
        Assert.Null(this.Price(Quote()));
        Assert.Null(PriceAdvisor.Suggest(Item(), null, this.settings));
    }

    [Fact]
    public void NeverBelowVendorPrice() => Assert.Equal(10, this.Price(Quote(min: 3, average: 3)));

    [Fact]
    public void NormalQualityCompetesWithCheaperHighQualityButNotTheOtherWayAround()
    {
        var quote = Quote(min: 1000, average: 1000, hqMin: 800, hqAverage: 900);
        Assert.Equal(799, this.Price(quote));
        Assert.Equal(1999, this.Price(Quote(min: 100, average: 100, hqMin: 2000, hqAverage: 2000), hq: true));
    }

    private int? Live(MarketQuote? quote, params LiveListing[] listings) =>
        PriceAdvisor.SuggestLive(Item(vendor: 10), listings, quote, this.settings)?.UnitPrice;

    [Fact]
    public void LivePricesSkipBaitMannequinsAndOwnListings()
    {
        var quote = Quote(min: 1, average: 1000);
        Assert.Equal(899, this.Live(quote, new(20, false, false, false), new(900, false, false, false), new(950, false, false, false)));
        Assert.Equal(899, this.Live(quote, new(800, false, false, true), new(900, false, false, false)));
        Assert.Equal(850, this.Live(quote, new(850, false, true, false), new(900, false, false, false)));
        Assert.Equal(1000, this.Live(quote));
        Assert.Null(this.Live(null));
    }

    [Fact]
    public void PlansListingsInChunksWithALimitPerItem()
    {
        var clean = new CleanupSettings();
        clean.Rules.Set(200, false, RuleAction.Market);
        clean.Rules.Set(201, false, RuleAction.Market);
        var verdicts = new[] { Item(200, quantity: 500), Item(201, quantity: 120, slot: 1), Item(202, slot: 2) }
            .Select(i => Advisor.Evaluate(i, Quote(min: i.Def.Id == 201 ? 5000 : 100, average: 1000), clean, Context()));
        var plan = MarketPlanner.Plan(verdicts, clean.Market);
        Assert.Equal([(201u, 99), (200u, 99), (200u, 99), (201u, 21)], plan.Select(l => (l.Stack.Def.Id, l.Quantity)));
    }

    [Fact]
    public void RemaindersBelowTheMinimumProfitAreNotListed()
    {
        var clean = new CleanupSettings();
        clean.PolicyFor(ItemKind.Misc).Market = true;
        var verdict = Advisor.Evaluate(Item(quantity: 100), Quote(min: 101, average: 100), clean, Context());
        Assert.Equal([99], MarketPlanner.Plan([verdict], clean.Market).Select(l => l.Quantity));
    }

    [Fact]
    public void HighQualityVendorPriceRoundsUp()
    {
        Assert.Equal(2, Item(vendor: 1, hq: true).VendorUnitPrice);
        Assert.Equal(220, Item(vendor: 200, hq: true).VendorUnitPrice);
    }
}

public class ListingGuardTests
{
    private static PlannedListing Plan(RuleAction? action, int minimum = 0)
    {
        var settings = new CleanupSettings();
        if (action is not null)
        {
            settings.Rules.Set(100, false, action);
            settings.Rules.Entries[100].MinUnitPrice = minimum;
        }

        var verdict = Advisor.Evaluate(Gear(), Quote(min: 10_001, average: 10_000), settings, Context());
        Assert.Equal(CleanupAction.Market, verdict.Action);
        return Assert.Single(MarketPlanner.Plan([verdict], settings.Market));
    }

    [Fact]
    public void RejectsCollapsedPricesUnlessAskedFor()
    {
        var market = new MarketSettings();
        Assert.Null(ListingGuard.FindProblem(Plan(null), 9_000, market));
        Assert.Contains("dropped", ListingGuard.FindProblem(Plan(null), 4_000, market));
        Assert.Null(ListingGuard.FindProblem(Plan(RuleAction.Market), 4_000, market));
        Assert.Contains("minimum", ListingGuard.FindProblem(Plan(RuleAction.Market, 5_000), 4_000, market));
    }
}

public class ScarceDataTests
{
    private static MarketQuote Elsewhere(double price) => Quote(sales: 0) with { Nq = new QualityQuote(null, null, null, 0, null, price) };

    private static Verdict Evaluate(MarketQuote quote) => Advisor.Evaluate(Gear(), quote, new CleanupSettings(), Context());

    [Fact]
    public void ParsesPricesFromTheRestOfTheRegionAndFailedItems()
    {
        const string json = """
            {"results":[{"itemId":1,"nq":{"minListing":{"region":{"price":70}},"averageSalePrice":{"region":{"price":50}}},"hq":{"minListing":{"dc":{"price":90}}}}],"failedItems":[7]}
            """;
        var quote = Assert.Single(UniversalisParser.ParseAggregated(json, 73));
        Assert.Equal(50, quote.Nq.Elsewhere);
        Assert.Equal(90, quote.Hq.Elsewhere);
    }

    /// <summary>An item nobody trades on the home world may still be worth a fortune.</summary>
    [Fact]
    public void ItemsWithoutHomeWorldDataAreNotVendoredWhenValuableElsewhere()
    {
        var verdict = Evaluate(Elsewhere(250_000));
        Assert.Equal(CleanupAction.Keep, verdict.Action);
        Assert.Contains("rarely sells", verdict.Reason);
        Assert.Equal(CleanupAction.Vendor, Evaluate(Elsewhere(300)).Action);
    }

    [Fact]
    public void ItemsTheServiceCannotPriceAreKept()
    {
        var verdict = Evaluate(MarketQuote.Unknown(100));
        Assert.Equal(CleanupAction.Keep, verdict.Action);
        Assert.Contains("No price information", verdict.Reason);
    }

    [Fact]
    public void MarketableItemsWithoutAnyDemandAreNotCalledVendorOnly() => Assert.Contains("No demand", Evaluate(Quote(sales: 0)).Reason);

    [Fact]
    public void FantasyListingsAreCappedByPricesElsewhere()
    {
        var quote = Quote(min: 90_000_000, sales: 0) with { Nq = new QualityQuote(90_000_000, null, null, 0, null, 1000) };
        Assert.Equal(2000, PriceAdvisor.Suggest(Gear(), quote, new MarketSettings())!.UnitPrice);
    }
}

public class ReviewRegressionTests
{
    private static MarketQuote OnlyElsewhere(double? home, double elsewhere) =>
        Quote(sales: 0) with { Nq = new QualityQuote(home, null, null, 0, null, elsewhere) };

    /// <summary>A single absurd price in another region must not turn an honest listing at home into bait.</summary>
    [Fact]
    public void PricesElsewhereNeverMakeHomeListingsLookLikeBait()
    {
        var quote = OnlyElsewhere(1000, 47_000_000);
        Assert.Equal(999, PriceAdvisor.Suggest(Item(vendor: 10), quote, new MarketSettings())!.UnitPrice);

        LiveListing[] live = [new(1000, false, false, false)];
        Assert.Equal(999, PriceAdvisor.SuggestLive(Item(vendor: 10), live, quote, new MarketSettings())!.UnitPrice);
        Assert.Null(Repricer.Decide(Item(vendor: 10), 1500, live, quote, null, new MarketSettings()).NewPrice);
        Assert.NotNull(Repricer.WhyKeep(Item(vendor: 10), quote, null));
    }

    /// <summary>With no sales at home, one bait listing there is all that the price rests on.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(5000)]
    public void BaitListingsDoNotSendValuableItemsToTheVendor(double bait)
    {
        var verdict = Advisor.Evaluate(Gear(), OnlyElsewhere(bait, 250_000), new CleanupSettings(), Context());
        Assert.Equal(CleanupAction.Keep, verdict.Action);
        Assert.Contains("other worlds", verdict.Reason);

        var oneOldSale = Quote(sales: 0) with { Nq = new QualityQuote(null, null, 5000, 0, null, 30_000) };
        Assert.Equal(CleanupAction.Keep, Advisor.Evaluate(Gear(), oneOldSale, new CleanupSettings(), Context()).Action);
        Assert.Equal(CleanupAction.Vendor, Advisor.Evaluate(Gear(), OnlyElsewhere(1, 300), new CleanupSettings(), Context()).Action);
    }

    [Fact]
    public void AlwaysListRulesDoNotFollowABaitListing()
    {
        var settings = new CleanupSettings();
        settings.Rules.Set(100, false, RuleAction.Market);
        var quote = OnlyElsewhere(null, 100_000);
        var planned = Assert.Single(MarketPlanner.Plan([Advisor.Evaluate(Gear(), quote, settings, Context())], settings.Market));
        LiveListing[] live = [new(1, false, false, false)];
        var price = PriceAdvisor.SuggestLive(planned.Stack, live, quote, settings.Market)!.UnitPrice;
        Assert.Contains("dropped", ListingGuard.FindProblem(planned, price, settings.Market));
    }

    [Fact]
    public void AlwaysListRulesAreNotStoppedByTheSmallestPayout()
    {
        var settings = new CleanupSettings();
        settings.Rules.Set(100, false, RuleAction.Market);
        var verdict = Advisor.Evaluate(Gear(), Quote(min: 1501, average: 1500), settings, Context());
        var planned = Assert.Single(MarketPlanner.Plan([verdict], settings.Market));
        Assert.Null(ListingGuard.FindProblem(planned, planned.UnitPrice, settings.Market));
    }
}

public class RepriceTests
{
    [Fact]
    public void FollowsAPriceThatHasFallen()
    {
        Assert.Equal(299, this.Decide(400, Known, null, Other(300), Other(310), Other(320), Own(400)).NewPrice);
        Assert.Contains("far less", this.Decide(400, Known, null, Other(300), Other(310), Own(400)).Reason);
        Assert.Contains("too far", this.Decide(1000, Known, null, Other(300), Other(310), Other(320), Own(1000)).Reason);
    }

    [Fact]
    public void RaisesAPriceThatNobodyUndercuts() => Assert.Equal(899, this.Decide(300, Known, null, Other(900), Own(300)).NewPrice);

    private static readonly MarketQuote Known = Quote(min: 1000, average: 1000);
    private readonly MarketSettings settings = new();

    private static LiveListing Other(int price) => new(price, false, false, false);

    private static LiveListing Own(int price) => new(price, false, true, false);

    private RepriceDecision Decide(int current, MarketQuote? quote, ItemRule? rule, params LiveListing[] live) =>
        Repricer.Decide(Item(vendor: 10), current, live, quote, rule, this.settings);

    [Fact]
    public void UndercutsCompetitorsAndLeavesTheBestPriceAlone()
    {
        Assert.Equal(899, this.Decide(1000, Known, null, Other(900), Own(1000)).NewPrice);
        Assert.Null(this.Decide(900, Known, null, Own(900), Other(1000)).NewPrice);
    }

    [Fact]
    public void DoesNotFollowBaitOrCrashes()
    {
        Assert.Null(this.Decide(1000, Known, null, Other(5), Own(1000)).NewPrice);
        Assert.Contains("too far", this.Decide(5000, Known, null, Other(900)).Reason);
        Assert.Contains("vendor", this.Decide(12, Quote(min: 10, average: 10), null, Other(10)).Reason);
    }

    [Fact]
    public void WithoutPriceHistoryOrListingsNothingChanges()
    {
        Assert.Null(this.Decide(1000, null, null, Other(900)).NewPrice);
        Assert.Null(this.Decide(500, Known, null).NewPrice);
    }

    [Fact]
    public void RespectsTheMinimumOfTheRule()
    {
        var rule = new ItemRule { Action = RuleAction.Market, MinUnitPrice = 950 };
        Assert.Equal(950, this.Decide(1000, Known, rule, Other(900)).NewPrice);
        Assert.Null(this.Decide(950, Known, rule, Other(900)).NewPrice);
    }

    [Fact]
    public void LockedItemsKeepTheirPrice() =>
        Assert.Null(this.Decide(1000, Known, new ItemRule { Action = RuleAction.Lock }, Other(900)).NewPrice);
}
