namespace JunkAway.Core;

public sealed record PlannedListing(Verdict Verdict, int Quantity, int UnitPrice)
{
    public ItemStack Stack => this.Verdict.Stack;
}

public static class MarketPlanner
{
    /// <summary>The market board accepts at most this many units per listing.</summary>
    public const int MaxStack = 99;

    /// <summary>Splits market verdicts into individual listings, most valuable first.</summary>
    public static List<PlannedListing> Plan(IEnumerable<Verdict> verdicts, MarketSettings settings)
    {
        var chunk = Math.Clamp(settings.ListingStackSize, 1, MaxStack);
        var limit = Math.Max(1, settings.MaxListingsPerItem);
        var perItem = new Dictionary<uint, int>();
        var listings = new List<PlannedListing>();

        var candidates = verdicts
            .Where(v => v is { Action: CleanupAction.Market, Price: not null })
            .OrderByDescending(v => v.MarketTotal);

        foreach (var verdict in candidates)
        {
            var remaining = verdict.Quantity;
            var used = perItem.GetValueOrDefault(verdict.Stack.RuleKey);
            while (remaining > 0 && used < limit)
            {
                var quantity = Math.Min(chunk, remaining);

                // A small remainder is not worth a retainer slot, unless the player insists on listing this item.
                if (verdict.Rule is null && PriceAdvisor.Net(verdict.Price!.UnitPrice, quantity, settings) < settings.MinimumProfit)
                    break;

                listings.Add(new PlannedListing(verdict, quantity, verdict.Price!.UnitPrice));
                remaining -= quantity;
                used++;
            }

            perItem[verdict.Stack.RuleKey] = used;
        }

        return listings
            .OrderByDescending(l => PriceAdvisor.Net(l.UnitPrice, l.Quantity, settings))
            .ToList();
    }
}

public static class ListingGuard
{
    /// <summary>Even for items that should always be listed, a price this many times lower than planned is taken for bait.</summary>
    private const int BaitFactor = 5;

    /// <summary>
    /// Last check before a listing is confirmed, after live prices came in. Returns the reason to skip it, or null when it is fine.
    /// </summary>
    public static string? FindProblem(PlannedListing planned, int livePrice, MarketSettings settings)
    {
        var rule = planned.Verdict.Rule;
        if (rule is { MinUnitPrice: > 0 } && livePrice < rule.MinUnitPrice)
            return $"market price {livePrice:N0} is below your minimum";

        // An explicit rule means the player wants it listed regardless of profitability, but not for next to nothing.
        var isRule = rule?.Action == RuleAction.Market;
        if (livePrice < planned.UnitPrice / (isRule ? BaitFactor : 2))
            return $"price dropped from {planned.UnitPrice:N0} to {livePrice:N0}";
        if (isRule)
            return null;

        var payout = PriceAdvisor.Net(livePrice, planned.Quantity, settings);
        if (payout <= planned.Stack.VendorUnitPrice * planned.Quantity)
            return "a vendor would pay more";
        return payout < settings.MinimumProfit ? $"it would only bring {payout:N0} gil by now" : null;
    }
}

/// <param name="NewPrice">Null when the listing should stay as it is.</param>
public sealed record RepriceDecision(int? NewPrice, string Reason);

/// <summary>Decides whether something that is already for sale needs a different price.</summary>
public static class Repricer
{
    /// <summary>What can be told without asking the market board: why the price stays as it is, or null.</summary>
    public static string? WhyKeep(ItemStack stack, MarketQuote? quote, ItemRule? rule) =>
        rule?.Action == RuleAction.Lock ? "locked"
        // Without knowing what an item normally goes for, bait listings cannot be told from real ones.
        : quote is null || !PriceAdvisor.HasPastSales(stack, quote) ? "no past sales to compare with"
        : null;

    public static RepriceDecision Decide(
        ItemStack stack, int currentPrice, IEnumerable<LiveListing> live, MarketQuote? quote, ItemRule? rule, MarketSettings settings)
    {
        if (quote is null || WhyKeep(stack, quote, rule) is not null)
            return new RepriceDecision(null, WhyKeep(stack, quote, rule) ?? "no price available");

        // The listing itself should be among them, so an empty board means that something went wrong.
        var listings = live.ToList();
        if (listings.Count == 0)
            return new RepriceDecision(null, "the market board shows no listings");

        if (PriceAdvisor.SuggestLive(stack, listings, quote, settings) is not { } suggestion)
            return new RepriceDecision(null, "no price available");

        var price = Math.Max(suggestion.UnitPrice, rule?.MinUnitPrice ?? 0);
        if (price == currentPrice)
            return new RepriceDecision(null, "already well priced");
        if (price < currentPrice && price < currentPrice * (100L - Math.Clamp(settings.MaxPriceDropPercent, 0, 100)) / 100)
            return new RepriceDecision(null, $"dropped too far, from {currentPrice:N0} to {price:N0}");
        if (price > currentPrice && WouldLeap(currentPrice, price, stack, listings, settings))
            return new RepriceDecision(null, $"others ask for far less than {price:N0}");
        if (PriceAdvisor.Net(price, stack.Quantity, settings) <= stack.VendorUnitPrice * stack.Quantity)
            return new RepriceDecision(null, "a vendor would pay more");
        return new RepriceDecision(price, suggestion.Basis);
    }

    /// <summary>A price that leaps up could never come down again, so that needs a market without cheaper offers.</summary>
    private static bool WouldLeap(int currentPrice, int price, ItemStack stack, List<LiveListing> listings, MarketSettings settings)
    {
        var share = (100L - Math.Clamp(settings.MaxPriceDropPercent, 0, 100)) / 100d;
        return currentPrice < price * share
            && listings.Any(l => l is { IsOwn: false, OnMannequin: false, UnitPrice: > 0 } && (!stack.IsHq || l.IsHq) && l.UnitPrice < price * share);
    }
}
