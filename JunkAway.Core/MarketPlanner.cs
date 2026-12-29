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
            var remaining = verdict.Stack.Quantity;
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
    /// <summary>
    /// Last check before a listing is confirmed, after live prices came in. Returns the reason to skip it, or null when it is fine.
    /// </summary>
    public static string? FindProblem(PlannedListing planned, int livePrice, MarketSettings settings)
    {
        var rule = planned.Verdict.Rule;
        if (rule is { MinUnitPrice: > 0 } && livePrice < rule.MinUnitPrice)
            return $"market price {livePrice:N0} is below your minimum";

        // An explicit rule means the player wants it listed regardless of profitability.
        if (rule?.Action == RuleAction.Market)
            return null;

        if (livePrice < planned.UnitPrice / 2)
            return $"price dropped from {planned.UnitPrice:N0} to {livePrice:N0}";

        return PriceAdvisor.Net(livePrice, planned.Quantity, settings) <= planned.Stack.VendorUnitPrice * planned.Quantity
            ? "a vendor would pay more"
            : null;
    }
}
