using System.Text.Json;

namespace JunkAway.Core;

/// <summary>Prices for one quality of one item. Null means the source had no data.</summary>
public sealed record QualityQuote(double? MinListing, double? AverageSale, double? RecentSale, double DailySales, double? DataCenterMinListing)
{
    public static readonly QualityQuote Empty = new(null, null, null, 0, null);
}

public sealed record MarketQuote(uint ItemId, QualityQuote Nq, QualityQuote Hq, DateTimeOffset? UploadedAt)
{
    public QualityQuote For(bool hq) => hq ? this.Hq : this.Nq;
}

public sealed record PriceSuggestion(int UnitPrice, string Basis);

public static class UniversalisParser
{
    /// <summary>Parses a response of the /aggregated endpoint. Items without any data are returned with empty quotes.</summary>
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
            Number(quality, "minListing", "dc", "price"));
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

    /// <summary>Suggests an asking price from crowd-sourced data, or null when there is nothing to go by.</summary>
    public static PriceSuggestion? Suggest(ItemStack stack, MarketQuote? quote, MarketSettings settings)
    {
        if (quote is null)
            return null;

        var quality = quote.For(stack.IsHq);
        var reference = quality.AverageSale ?? quality.RecentSale;
        var lowest = quality.MinListing;

        // Buyers of a normal quality item will happily take a cheaper high quality one.
        if (!stack.IsHq && quote.Hq.MinListing is { } hqLowest && (lowest is null || hqLowest < lowest))
            lowest = hqLowest;

        return Decide(stack, lowest, reference, settings);
    }

    /// <summary>Same as <see cref="Suggest"/>, but against the listings the game is showing right now.</summary>
    public static PriceSuggestion? SuggestLive(ItemStack stack, IEnumerable<LiveListing> listings, MarketQuote? quote, MarketSettings settings)
    {
        var quality = quote?.For(stack.IsHq);
        var reference = quality?.AverageSale ?? quality?.RecentSale;
        var floor = Floor(reference, settings);

        var competing = listings
            .Where(l => !l.OnMannequin && l.UnitPrice > 0 && (!stack.IsHq || l.IsHq))
            .OrderBy(l => l.UnitPrice)
            .ToList();

        // Skip past bait listings to the first serious competitor.
        var target = competing.FirstOrDefault(l => l.UnitPrice >= floor) ?? competing.FirstOrDefault();
        if (target is null)
            return Decide(stack, null, reference, settings);

        // Matching our own retainers avoids a price war with ourselves.
        if (target.IsOwn && target.UnitPrice >= floor)
            return Clamp(stack, target.UnitPrice, "matches your own listing");

        return Decide(stack, target.UnitPrice, reference, settings);
    }

    /// <summary>Payout after tax.</summary>
    public static long Net(long unitPrice, int quantity, MarketSettings settings) =>
        unitPrice * quantity * (100 - Math.Clamp(settings.TaxPercent, 0, 100)) / 100;

    private static double Floor(double? reference, MarketSettings settings) =>
        reference is { } value ? value * settings.LowballPercent / 100d : 0;

    private static PriceSuggestion? Decide(ItemStack stack, double? lowest, double? reference, MarketSettings settings)
    {
        if (lowest is null)
            return reference is null ? null : Clamp(stack, reference.Value, "average sale, nobody else is selling");

        if (lowest < Floor(reference, settings))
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
