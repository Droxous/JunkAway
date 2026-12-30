namespace JunkAway.Core;

/// <summary>Something a retainer has for sale.</summary>
public sealed record ListedItem(uint ItemId, bool IsHq, int Quantity, int UnitPrice)
{
    /// <summary>When it was first seen.</summary>
    public DateTime Since { get; init; }
}

public sealed class RetainerListings
{
    public string Name { get; set; } = string.Empty;

    /// <summary>The character it belongs to. Never leaves this computer.</summary>
    public ulong Owner { get; set; }

    public DateTime SeenAt { get; set; }

    public List<ListedItem> Items { get; set; } = [];
}

/// <param name="From">When it was last seen for sale.</param>
/// <param name="Until">When it was noticed missing.</param>
public sealed record Sale(DateTime From, DateTime Until, string Retainer, ulong Owner, uint ItemId, bool IsHq, int Quantity, int UnitPrice);

/// <summary>
/// Remembers what retainers have for sale. Whatever is gone when the player looks again has been sold, as nobody but the player can take
/// things back.
/// </summary>
public sealed class SalesLedger
{
    public const int SlotsPerRetainer = 20;

    private const int MaxSales = 2000;

    public Dictionary<ulong, RetainerListings> Retainers { get; set; } = [];

    /// <summary>Oldest first.</summary>
    public List<Sale> Sales { get; set; } = [];

    /// <summary>Takes note of what a retainer has for sale right now.</summary>
    /// <param name="stillOpen">
    /// True when the player has been looking at this retainer's listings since the last call. What disappears then was taken back.
    /// </param>
    /// <returns>True when anything has changed.</returns>
    public bool Observe(ulong retainerId, string name, ulong owner, IReadOnlyList<ListedItem> current, DateTime now, bool stillOpen)
    {
        var known = this.Retainers.GetValueOrDefault(retainerId);
        var before = known?.Items.ToList() ?? [];

        // Contents that vanish all at once have not been sold or taken back, they have been unloaded.
        if (stillOpen && current.Count == 0 && before.Count > 1)
            return false;

        var items = new ListedItem?[current.Count];
        for (var exact = 1; exact >= 0; exact--)
        {
            for (var i = 0; i < current.Count; i++)
            {
                if (items[i] is not null)
                    continue;

                // A different price only means that it was changed elsewhere, for example on another computer.
                var item = current[i];
                var match = before.FindIndex(b => b.ItemId == item.ItemId && b.IsHq == item.IsHq && b.Quantity == item.Quantity && (exact == 0 || b.UnitPrice == item.UnitPrice));
                if (match < 0)
                    continue;
                items[i] = item with { Since = before[match].Since };
                before.RemoveAt(match);
            }
        }

        var updated = items.Select((item, i) => item ?? current[i] with { Since = now }).ToList();
        if (!stillOpen)
        {
            this.Sales.AddRange(before.Select(b => new Sale(known!.SeenAt, now, name, owner, b.ItemId, b.IsHq, b.Quantity, b.UnitPrice)));
            if (this.Sales.Count > MaxSales)
                this.Sales.RemoveRange(0, this.Sales.Count - MaxSales);
        }

        var changed = known is null || !stillOpen || !known.Items.SequenceEqual(updated);
        this.Retainers[retainerId] = new RetainerListings { Name = name, Owner = owner, SeenAt = now, Items = updated };
        return changed;
    }

    /// <summary>
    /// True when another retainer had exactly the same for sale. Right after a retainer's listings open, that most likely means that the
    /// game still shows the ones from before, and taking them seriously would make everything look sold.
    /// </summary>
    public bool LooksLikeAnother(ulong retainerId, IReadOnlyList<ListedItem> current) =>
        current.Count > 0 && this.Retainers.Any(r => r.Key != retainerId && r.Value.Items.Select(i => i with { Since = default }).SequenceEqual(current.Select(i => i with { Since = default })));

    /// <summary>The character's retainers, without those that were dismissed in the meantime.</summary>
    public IEnumerable<RetainerListings> Hired(ulong owner, IReadOnlyCollection<ulong> hired) =>
        this.Retainers.Where(r => r.Value.Owner == owner && (hired.Count == 0 || hired.Contains(r.Key))).Select(r => r.Value);

    /// <summary>Market slots that were free when each retainer was last seen, or null before all of them have been.</summary>
    /// <param name="hired">All retainers that the character has, or empty while that is unknown.</param>
    public int? FreeSlots(ulong owner, IReadOnlyCollection<ulong> hired)
    {
        if (hired.Any(id => !this.Retainers.ContainsKey(id)))
            return null;

        var retainers = this.Hired(owner, hired).ToList();
        return retainers.Count == 0 ? null : retainers.Sum(r => Math.Max(0, SlotsPerRetainer - r.Items.Count));
    }
}

/// <summary>Takes a weak listing down to make room for a better one.</summary>
public sealed record Swap(string Retainer, ListedItem Out, PlannedListing In, long Gain);

public static class SwapAdvisor
{
    /// <summary>Swapping is manual work, so the new listing has to be clearly better.</summary>
    private const double MinimumAdvantage = 1.5;

    private const int DaysToSell = 7;

    /// <summary>Pairs what found no free slot with the listings that are least likely to bring anything.</summary>
    public static List<Swap> Suggest(
        IEnumerable<RetainerListings> retainers, IReadOnlyList<PlannedListing> planned, int freeSlots, Func<uint, MarketQuote?> quoteOf, MarketSettings settings)
    {
        var weakest = retainers
            .SelectMany(r => r.Items.Select(item => (r.Name, Item: item, Worth: Worth(item, quoteOf(item.ItemId), settings))))
            .Where(l => l.Worth is not null)
            .OrderBy(l => l.Worth)
            .ToList();
        var waiting = planned
            .Skip(freeSlots)
            .Select(p => (Listing: p, Worth: Expected(p.UnitPrice, p.Quantity, p.Verdict.Quote?.For(p.Stack.IsHq), settings)))
            .OrderByDescending(p => p.Worth);

        var swaps = new List<Swap>();
        foreach (var ((listing, worth), old) in waiting.Zip(weakest))
        {
            if (worth < settings.MinimumProfit || worth < old.Worth * MinimumAdvantage)
                break;
            swaps.Add(new Swap(old.Name, old.Item, listing, (long)(worth - old.Worth!.Value)));
        }

        return swaps;
    }

    private static double? Worth(ListedItem item, MarketQuote? quote, MarketSettings settings)
    {
        if (quote is not { IsKnown: true })
            return null;

        // Whoever asks for far more than usual will wait for a long time.
        var quality = quote.For(item.IsHq);
        var usual = quality.AverageSale ?? quality.RecentSale;
        var worth = Expected(item.UnitPrice, item.Quantity, quality, settings);
        return usual is { } price && item.UnitPrice > price * 2 ? worth * price / item.UnitPrice : worth;
    }

    /// <summary>Payout, weighed by how much of it is likely to sell within a week.</summary>
    private static double Expected(int unitPrice, int quantity, QualityQuote? quality, MarketSettings settings) =>
        PriceAdvisor.Net(unitPrice, quantity, settings) * Math.Min(1, (quality?.DailySales ?? 0) * DaysToSell / Math.Max(1, quantity));
}
