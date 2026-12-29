using static JunkAway.Core.Tests.TestData;

namespace JunkAway.Core.Tests;

public class MarketTests
{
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
