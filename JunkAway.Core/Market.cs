using System.Text.Json;

namespace JunkAway.Core;

/// <summary>Prices for one quality of one item. Null means the source had no data.</summary>
/// <param name="Elsewhere">Typical price in the data center or region, for items that nobody trades on the home world.</param>
public sealed record QualityQuote(
    double? MinListing, double? AverageSale, double? RecentSale, double DailySales, double? DataCenterMinListing, double? Elsewhere = null)
{
    public static readonly QualityQuote Empty = new(null, null, null, 0, null);
}

public sealed record MarketQuote(uint ItemId, QualityQuote Nq, QualityQuote Hq, DateTimeOffset? UploadedAt)
{
    /// <summary>False when the service could not say anything about the item, which is different from nobody trading it.</summary>
    public bool IsKnown { get; init; } = true;

    public static MarketQuote Unknown(uint itemId) => new(itemId, QualityQuote.Empty, QualityQuote.Empty, null) { IsKnown = false };

    public QualityQuote For(bool hq) => hq ? this.Hq : this.Nq;
}

public sealed record PriceSuggestion(int UnitPrice, string Basis);

public static class UniversalisParser
{
    /// <summary>Parses a response of the /aggregated endpoint. Items the service failed to look up are left out.</summary>
    public static IReadOnlyList<MarketQuote> ParseAggregated(string json, uint worldId)
    {
        using var document = JsonDocument.Parse(json);
        var quotes = new List<MarketQuote>();
        var root = document.RootElement;

        if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            foreach (var result in results.EnumerateArray())
            {
                quotes.Add(new MarketQuote(
                    result.GetProperty("itemId").GetUInt32(),
                    ParseQuality(result, "nq"),
                    ParseQuality(result, "hq"),
                    ParseUpload(result, worldId)));
            }
        }

        return quotes;
    }

    private static QualityQuote ParseQuality(JsonElement result, string name)
    {
        if (!result.TryGetProperty(name, out var quality) || quality.ValueKind != JsonValueKind.Object)
            return QualityQuote.Empty;

        return new QualityQuote(
            Number(quality, "minListing", "world", "price"),
            Number(quality, "averageSalePrice", "world", "price"),
            Number(quality, "recentPurchase", "world", "price"),
            Number(quality, "dailySaleVelocity", "world", "quantity") ?? 0,
            Number(quality, "minListing", "dc", "price"),
            Number(quality, "averageSalePrice", "dc", "price")
                ?? Number(quality, "averageSalePrice", "region", "price")
                ?? Number(quality, "minListing", "dc", "price")
                ?? Number(quality, "minListing", "region", "price"));
    }

    private static double? Number(JsonElement element, params ReadOnlySpan<string> path)
    {
        foreach (var part in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(part, out element))
                return null;
        }

        return element.ValueKind == JsonValueKind.Number ? element.GetDouble() : null;
    }

    private static DateTimeOffset? ParseUpload(JsonElement result, uint worldId)
    {
        if (!result.TryGetProperty("worldUploadTimes", out var times) || times.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var time in times.EnumerateArray())
        {
            if (time.GetProperty("worldId").GetUInt32() == worldId)
                return DateTimeOffset.FromUnixTimeMilliseconds(time.GetProperty("timestamp").GetInt64());
        }

        return null;
    }
}

/// <summary>A competing listing as reported by the game itself.</summary>
public sealed record LiveListing(int UnitPrice, bool IsHq, bool IsOwn, bool OnMannequin);

public static class PriceAdvisor
{
    public const int MaxUnitPrice = 999_999_999;

    private const int FallenListings = 3;
    private const double FallenSpread = 1.25;

    /// <summary>Suggests an asking price from crowd-sourced data, or null when there is nothing to go by.</summary>
    public static PriceSuggestion? Suggest(ItemStack stack, MarketQuote? quote, MarketSettings settings)
    {
        if (quote is null)
            return null;

        var quality = quote.For(stack.IsHq);
        var lowest = quality.MinListing;

        // Buyers of a normal quality item will happily take a cheaper high quality one.
        if (!stack.IsHq && quote.Hq.MinListing is { } hqLowest && (lowest is null || hqLowest < lowest))
            lowest = hqLowest;

        return Decide(stack, lowest, quality, Floor(quality, settings), settings);
    }

    /// <summary>Same as <see cref="Suggest"/>, but against the listings the game is showing right now.</summary>
    public static PriceSuggestion? SuggestLive(ItemStack stack, IEnumerable<LiveListing> listings, MarketQuote? quote, MarketSettings settings)
    {
        var quality = quote?.For(stack.IsHq) ?? QualityQuote.Empty;
        var floor = Floor(quality, settings);

        var competing = listings
            .Where(l => !l.OnMannequin && l.UnitPrice > 0 && (!stack.IsHq || l.IsHq))
            .OrderBy(l => l.UnitPrice)
            .ToList();
        if (HasFallen(competing, floor))
            floor = 0;

        // Skip past bait listings to the first serious competitor.
        var target = competing.FirstOrDefault(l => l.UnitPrice >= floor) ?? competing.FirstOrDefault();
        if (target is null)
            return Decide(stack, null, quality, floor, settings);

        // Matching our own retainers avoids a price war with ourselves.
        if (target.IsOwn && target.UnitPrice >= floor)
            return Clamp(stack, target.UnitPrice, "matches your own listing");

        return Decide(stack, target.UnitPrice, quality, floor, settings);
    }

    /// <summary>True when the item has been sold on the home world, so that its usual price there is known.</summary>
    public static bool HasPastSales(ItemStack stack, MarketQuote quote) => HomePrice(quote.For(stack.IsHq)) is not null;

    /// <summary>What a stack usually brings on other worlds after tax. Null when regular sales at home say more about its value.</summary>
    public static long? ValueElsewhere(ItemStack stack, MarketQuote quote, MarketSettings settings) =>
        stack.CanListOnMarket && quote.For(stack.IsHq) is { Elsewhere: { } price } quality
        && (quality.AverageSale is null || quality.DailySales < settings.MinimumDailySales || HasOddSales(quality, settings))
            ? Net((long)Math.Min(price, MaxUnitPrice), stack.Quantity, settings)
            : null;

    /// <summary>What one unit of a material brings, at a vendor or on the market if it sells there. Null while its price is unknown.</summary>
    public static double? MaterialValue(ItemDef def, MarketQuote? quote, MarketSettings settings)
    {
        if (!def.Marketable)
            return def.VendorPrice;
        if (quote is not { IsKnown: true })
            return null;

        var quality = quote.Nq;
        var price = Math.Min(quality.MinListing ?? double.MaxValue, HomePrice(quality) ?? double.MaxValue);
        return quality.DailySales < settings.MinimumDailySales || price == double.MaxValue
            ? def.VendorPrice
            : Math.Max(def.VendorPrice, price * (100 - Math.Clamp(settings.TaxPercent, 0, 100)) / 100);
    }

    /// <summary>Payout after tax.</summary>
    public static long Net(long unitPrice, int quantity, MarketSettings settings) =>
        unitPrice * quantity * (100 - Math.Clamp(settings.TaxPercent, 0, 100)) / 100;

    private static double? HomePrice(QualityQuote quality) => quality.AverageSale ?? quality.RecentSale;

    /// <summary>True when sales at home were far below both what is asked there and the price elsewhere, such as one sale by mistake.</summary>
    private static bool HasOddSales(QualityQuote quality, MarketSettings settings) =>
        HomePrice(quality) is { } value
        && value < quality.MinListing * settings.LowballPercent / 100d
        && value < quality.Elsewhere * settings.LowballPercent / 100d;

    /// <summary>
    /// True when several others ask for about the same low price. One of them may be bait, but together they show that the price has fallen.
    /// </summary>
    private static bool HasFallen(List<LiveListing> competing, double floor)
    {
        var low = competing.Where(l => !l.IsOwn && l.UnitPrice < floor).Take(FallenListings).ToList();
        return low.Count == FallenListings && low[^1].UnitPrice <= low[0].UnitPrice * FallenSpread;
    }

    /// <summary>
    /// Listings below this are considered bait. Only sales at home count here: prices elsewhere may rest on a single absurd
    /// listing, which would make every honest one at home look like bait.
    /// </summary>
    private static double Floor(QualityQuote quality, MarketSettings settings) =>
        HomePrice(quality) is { } value ? value * settings.LowballPercent / 100d : 0;

    private static PriceSuggestion? Decide(ItemStack stack, double? lowest, QualityQuote quality, double floor, MarketSettings settings)
    {
        var reference = HasOddSales(quality, settings) ? quality.Elsewhere : HomePrice(quality) ?? quality.Elsewhere;
        if (lowest is null)
            return reference is null ? null : Clamp(stack, reference.Value, "average sale, nobody else is selling");

        if (lowest < floor)
            return Clamp(stack, reference!.Value, "average sale, lowest listing looks like bait");

        var undercut = settings.UndercutMode switch
        {
            UndercutMode.Gil => lowest.Value - Math.Max(0, settings.UndercutGil),
            UndercutMode.Percent => lowest.Value * (1 - (Math.Clamp(settings.UndercutPercent, 0f, 50f) / 100d)),
            _ => lowest.Value,
        };

        if (reference is { } average && settings.CeilingPercent > 0)
        {
            var ceiling = average * settings.CeilingPercent / 100d;
            if (undercut > ceiling)
                return Clamp(stack, ceiling, "capped, listings are far above the average sale");
        }

        return Clamp(stack, undercut, settings.UndercutMode == UndercutMode.Match ? "matches lowest listing" : "undercuts lowest listing");
    }

    private static PriceSuggestion Clamp(ItemStack stack, double price, string basis)
    {
        // Selling below what any vendor pays makes no sense, whatever the listings say.
        var minimum = Math.Max(1, stack.VendorUnitPrice);
        return new PriceSuggestion((int)Math.Clamp(Math.Floor(price), minimum, MaxUnitPrice), basis);
    }
}
