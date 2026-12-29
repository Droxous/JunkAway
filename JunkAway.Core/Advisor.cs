namespace JunkAway.Core;

public enum ProtectionKind
{
    // These can never be overridden by a rule.
    Locked,
    Equipped,
    Gearset,
    SoulCrystal,
    Currency,

    // These only stop automatic decisions.
    Upgrade,
    ItemLevel,
    Melded,
    Spiritbound,
    Unlearned,
    Armoire,
    Personalized,
    Rarity,
    UniqueUntradable,
    ExchangeCurrency,
    Collectable,
}

public sealed record Protection(ProtectionKind Kind, string Text)
{
    public bool IsHard => this.Kind <= ProtectionKind.Currency;
}

public sealed record Verdict
{
    public required ItemStack Stack { get; init; }

    public required CleanupAction Action { get; init; }

    /// <summary>One sentence explaining the outcome.</summary>
    public required string Reason { get; init; }

    public IReadOnlyList<Protection> Protections { get; init; } = [];

    /// <summary>Things worth knowing that do not change the outcome.</summary>
    public IReadOnlyList<string> Tips { get; init; } = [];

    public ItemRule? Rule { get; init; }

    public MarketQuote? Quote { get; init; }

    public PriceSuggestion? Price { get; init; }

    public long VendorTotal { get; init; }

    /// <summary>Estimated payout after tax for the whole stack.</summary>
    public long? MarketTotal { get; init; }

    public bool IsHardProtected => this.Protections.Any(p => p.IsHard);

    /// <summary>Estimated earnings of the chosen action.</summary>
    public long Value => this.Action switch
    {
        CleanupAction.Vendor => this.VendorTotal,
        CleanupAction.Market => this.MarketTotal ?? 0,
        _ => 0,
    };
}

/// <summary>Facts about the character that decisions depend on.</summary>
public sealed record AdvisorContext(
    IReadOnlyList<GearsetInfo> Gearsets,
    IReadOnlyDictionary<uint, JobInfo> Jobs,
    DateTimeOffset Now)
{
    public int BestGearsetItemLevel { get; } = Gearsets.Count == 0 ? 0 : Gearsets.Max(g => g.ItemLevel);
}

/// <summary>Decides what should happen to a stack, and why. This is the only place that makes such decisions.</summary>
public static class Advisor
{
    public static Verdict Evaluate(ItemStack stack, MarketQuote? quote, CleanupSettings settings, AdvisorContext context)
    {
        var rule = settings.Rules.Find(stack.Def.Id, stack.IsHq);
        var protections = Protect(stack, rule, settings, context);
        var price = stack.CanListOnMarket ? PriceAdvisor.Suggest(stack, quote, settings.Market) : null;
        if (price is not null && rule is { MinUnitPrice: > 0 } && price.UnitPrice < rule.MinUnitPrice)
            price = new PriceSuggestion(rule.MinUnitPrice, "your minimum price");

        var verdict = new Verdict
        {
            Stack = stack,
            Action = CleanupAction.Keep,
            Reason = string.Empty,
            Protections = protections,
            Tips = Tips(stack, protections),
            Rule = rule,
            Quote = quote,
            Price = price,
            VendorTotal = stack.VendorUnitPrice * stack.Quantity,
            MarketTotal = price is null ? null : PriceAdvisor.Net(price.UnitPrice, stack.Quantity, settings.Market),
        };

        var (action, reason) = protections.FirstOrDefault(p => p.IsHard) is { } hard
            ? (CleanupAction.Keep, hard.Text)
            : rule is not null
                ? ApplyRule(verdict, rule)
                : protections.Count > 0
                    ? (CleanupAction.Keep, protections[0].Text)
                    : Automatic(verdict, settings, context);

        return verdict with { Action = action, Reason = reason };
    }

    private static (CleanupAction Action, string Reason) ApplyRule(Verdict verdict, ItemRule rule)
    {
        var stack = verdict.Stack;
        return rule.Action switch
        {
            RuleAction.Vendor when stack.CanSellToVendor => (CleanupAction.Vendor, "Your rule: always sell to vendors"),
            RuleAction.Vendor => (CleanupAction.Keep, "Vendors do not buy this"),
            RuleAction.Market when !stack.CanListOnMarket => (CleanupAction.Keep, "Cannot be listed on the market board"),
            RuleAction.Market when verdict.Price is null => (CleanupAction.Keep, "No market price available yet"),
            RuleAction.Market => (CleanupAction.Market, "Your rule: always list on the market"),
            RuleAction.Discard when stack.CanDiscard => (CleanupAction.Discard, "Your rule: always discard"),
            RuleAction.Discard => (CleanupAction.Keep, "The game does not allow discarding this"),
            _ => (CleanupAction.Keep, "Locked by you"),
        };
    }

    private static (CleanupAction Action, string Reason) Automatic(Verdict verdict, CleanupSettings settings, AdvisorContext context)
    {
        var stack = verdict.Stack;
        var policy = settings.PolicyFor(stack.Def.Kind);
        if (policy is { Vendor: false, Market: false, Discard: false })
            return (CleanupAction.Keep, $"{stack.Def.Kind.Label()} are left alone");

        if (stack.CanListOnMarket && verdict.Quote is null)
            return (CleanupAction.Keep, "Market price not checked yet");
        if (stack.CanListOnMarket && !verdict.Quote!.IsKnown)
            return (CleanupAction.Keep, "No price information available");

        var market = settings.Market;
        var marketTotal = verdict.MarketTotal ?? 0;
        var beatsVendor = marketTotal > 0 && marketTotal >= verdict.VendorTotal * market.VendorAdvantage;
        string? marketObstacle = null;

        if (policy.Market && beatsVendor && marketTotal >= market.MinimumProfit)
        {
            var sales = verdict.Quote!.For(stack.IsHq).DailySales;
            var age = context.Now - (verdict.Quote.UploadedAt ?? DateTimeOffset.MinValue);
            if (sales < market.MinimumDailySales)
                marketObstacle = "rarely sells";
            else if (age > TimeSpan.FromHours(market.MaxDataAgeHours))
                marketObstacle = "price data is outdated";
            else
                return (CleanupAction.Market, MarketReason(marketTotal, verdict.VendorTotal));
        }

        if (policy.Vendor && stack.CanSellToVendor)
        {
            if (beatsVendor && marketTotal >= settings.VendorGuard)
            {
                return (CleanupAction.Keep, marketObstacle is null
                    ? $"Worth about {marketTotal:N0} gil on the market"
                    : $"Worth about {marketTotal:N0} gil on the market, but {marketObstacle}");
            }

            return (CleanupAction.Vendor, VendorReason(stack, marketTotal, verdict.VendorTotal, beatsVendor));
        }

        if (policy.Discard && stack.CanDiscard && !stack.CanSellToVendor && !stack.CanListOnMarket)
            return (CleanupAction.Discard, "Nobody buys this");

        return (CleanupAction.Keep, marketObstacle is null ? "Not worth selling" : $"Could be listed, but {marketObstacle}");
    }

    private static string MarketReason(long marketTotal, long vendorTotal) => vendorTotal switch
    {
        0 => "Only other players buy this",
        _ when marketTotal >= vendorTotal * 20 => "Worth far more on the market",
        _ => $"Market pays {(double)marketTotal / vendorTotal:0.#}x the vendor price",
    };

    private static string VendorReason(ItemStack stack, long marketTotal, long vendorTotal, bool beatsVendor) => marketTotal switch
    {
        0 => stack.CanListOnMarket ? "No demand on the market" : "Only vendors buy this",
        _ when beatsVendor => "Worth too little to list on the market",
        _ when marketTotal > vendorTotal => "The market hardly pays more",
        _ => "A vendor pays the most",
    };

    private static List<Protection> Protect(ItemStack stack, ItemRule? rule, CleanupSettings settings, AdvisorContext context)
    {
        var def = stack.Def;
        var list = new List<Protection>();

        void Add(ProtectionKind kind, string text) => list.Add(new Protection(kind, text));

        if (rule?.Action == RuleAction.Lock)
            Add(ProtectionKind.Locked, "Locked by you");
        if (stack.Area == BagArea.Equipped)
            Add(ProtectionKind.Equipped, "Currently equipped");
        if (stack.Gearsets.Count > 0)
            Add(ProtectionKind.Gearset, $"Used in gear set {string.Join(", ", stack.Gearsets)}");
        if (def.Kind == ItemKind.SoulCrystal)
            Add(ProtectionKind.SoulCrystal, "Soul crystals are never touched");
        if (def.Kind is ItemKind.Currency or ItemKind.Crystal)
            Add(ProtectionKind.Currency, "Currency and crystals are never touched");

        if (def.IsGear)
        {
            if (settings.KeepUpgrades && FindUpgrade(def, context) is { } upgrade)
                Add(ProtectionKind.Upgrade, $"Upgrade for {upgrade.Name} (item level {def.ItemLevel})");
            if (settings.KeepItemLevelMargin > 0 && context.BestGearsetItemLevel > 0
                && def.ItemLevel > context.BestGearsetItemLevel - settings.KeepItemLevelMargin)
                Add(ProtectionKind.ItemLevel, $"Item level {def.ItemLevel} is close to your best gear");
            if (settings.KeepMelded && stack.MateriaCount > 0)
                Add(ProtectionKind.Melded, stack.MateriaCount == 1 ? "Has materia attached" : $"Has {stack.MateriaCount} materia attached");
            if (settings.KeepSpiritbound && stack.Spiritbond >= ItemStack.FullSpiritbond)
                Add(ProtectionKind.Spiritbound, "Fully spiritbound, extract the materia first");
            if (settings.KeepPersonalized && stack.Personalized)
                Add(ProtectionKind.Personalized, "Glamoured, dyed or crested");
        }

        if (settings.KeepUnlearned && stack.Unlearned)
            Add(ProtectionKind.Unlearned, "You have not learned this yet, use it instead");
        if (settings.KeepArmoire && def.ArmoireStorable)
            Add(ProtectionKind.Armoire, "Can be stored in the armoire for free");
        if (settings.KeepExchangeCurrency && def.ExchangeCurrency)
            Add(ProtectionKind.ExchangeCurrency, "Can be traded in at an exchange vendor");
        if (settings.KeepCollectables && stack.IsCollectable)
            Add(ProtectionKind.Collectable, "Collectable, better turned in");
        if (settings.KeepRarity > 0 && def.Rarity >= settings.KeepRarity)
            Add(ProtectionKind.Rarity, "Rare item");
        if (settings.KeepUniqueUntradable && def is { Unique: true, Untradable: true })
            Add(ProtectionKind.UniqueUntradable, "Unique and untradable, hard to replace");

        return list;
    }

    /// <summary>Finds a gear set that would gain item level from this piece on a job that can wear it right now.</summary>
    private static GearsetInfo? FindUpgrade(ItemDef def, AdvisorContext context)
    {
        if (def.Slot is not { } slot)
            return null;

        foreach (var gearset in context.Gearsets)
        {
            if (!context.Jobs.TryGetValue(gearset.JobId, out var job)
                || (def.JobMask & job.Mask) == 0
                || def.EquipLevel > job.Level)
                continue;

            if (!gearset.SlotItemLevels.TryGetValue(slot, out var current))
            {
                // An empty off-hand usually means the main hand occupies both.
                if (slot == GearSlot.OffHand)
                    continue;
                current = 0;
            }

            if (def.ItemLevel > current)
                return gearset;
        }

        return null;
    }

    private static List<string> Tips(ItemStack stack, List<Protection> protections)
    {
        var tips = new List<string>();
        if (stack.Def.ExpertDeliverySeals > 0 && protections.All(p => p.Kind is not (ProtectionKind.Equipped or ProtectionKind.Gearset)))
            tips.Add($"Expert delivery pays {stack.Def.ExpertDeliverySeals:N0} company seals");
        if (stack.Def is { Marketable: true, IsGear: true } && !stack.CanListOnMarket)
            tips.Add("Has been worn, so it can no longer be listed on the market");
        return tips;
    }
}
