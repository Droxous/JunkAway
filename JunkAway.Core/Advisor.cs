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
    Leveling,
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
    QuestItem,
    Wanted,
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

    /// <summary>Nothing can be decided until the price has been looked up.</summary>
    public bool NeedsPrice => this.Quote is null && this.Reason == Advisor.NoPriceYet;

    public IReadOnlyList<Protection> Protections { get; init; } = [];

    /// <summary>Things worth knowing that do not change the outcome.</summary>
    public IReadOnlyList<string> Tips { get; init; } = [];

    /// <summary>Why nobody needs this piece of gear, or null when that did not make a difference.</summary>
    public string? Spare { get; init; }

    /// <summary>True for blue gear from earlier expansions that stays only because the player has not said otherwise.</summary>
    public bool IsPastEndgame { get; init; }

    public ItemRule? Rule { get; init; }

    /// <summary>The group rule that applies. Never set together with <see cref="Rule"/>.</summary>
    public GroupRule? Group { get; init; }

    public MarketQuote? Quote { get; init; }

    public PriceSuggestion? Price { get; init; }

    public long VendorTotal { get; init; }

    /// <summary>Estimated payout after tax for the whole stack.</summary>
    public long? MarketTotal { get; init; }

    /// <summary>Units of the stack that stay behind, because the player always wants to have some.</summary>
    public int Reserved { get; init; }

    /// <summary>Units that the action applies to.</summary>
    public int Quantity => this.Stack.Quantity - this.Reserved;

    public bool IsHardProtected => this.Protections.Any(p => p.IsHard);

    /// <summary>Estimated earnings of the chosen action, in gil or, for deliveries, in company seals.</summary>
    public long Value => this.Action switch
    {
        CleanupAction.Vendor => this.Stack.VendorUnitPrice * this.Quantity,
        CleanupAction.Market => (this.MarketTotal ?? 0) * this.Quantity / Math.Max(1, this.Stack.Quantity),
        CleanupAction.Deliver => this.Stack.Def.ExpertDeliverySeals,
        _ => 0,
    };
}

/// <summary>Facts about the character that decisions depend on.</summary>
public sealed record AdvisorContext(
    IReadOnlyList<GearsetInfo> Gearsets,
    IReadOnlyDictionary<uint, JobInfo> Jobs,
    DateTimeOffset Now)
{
    /// <summary>Desynthesis stops teaching anything once the skill is this far above the item level.</summary>
    public const int DesynthSkillMargin = 50;

    /// <summary>True once the Grand Company accepts expert deliveries.</summary>
    public bool CanDeliver { get; init; }

    /// <summary>What the quests in the journal ask for.</summary>
    public IReadOnlySet<uint> QuestItems { get; init; } = new HashSet<uint>();

    /// <summary>What another plugin still needs, such as something it has just crafted.</summary>
    public IReadOnlySet<uint> WantedItems { get; init; } = new HashSet<uint>();

    /// <summary>Desynthesis skill by crafter. Crafters who cannot do it yet are missing.</summary>
    public IReadOnlyDictionary<uint, float> DesynthSkills { get; init; } = new Dictionary<uint, float>();

    /// <summary>What desynthesizing a piece usually brings, or null while too little is known about it.</summary>
    public Func<ItemDef, double?> DesynthValue { get; init; } = _ => null;

    /// <summary>The highest level in the game. Below it, all gear is only worn for a while.</summary>
    public int LevelCap { get; init; } = 100;

    /// <summary>Reads everything in bags, armoury chest and on the character, once it is needed.</summary>
    public Func<IReadOnlyList<ItemStack>> ReadGear { get; init; } = () => [];

    private GearNeeds? needs;

    /// <summary>Only a rule for one item takes away what a job needs. Group rules leave the best pieces alone.</summary>
    internal GearNeeds NeedsFor(ItemRules rules) => this.needs ??= new GearNeeds(
        this.ReadGear(), this.Jobs, this.Gearsets, s => rules.Find(s.Def.Id, s.IsHq) is { Action: not RuleAction.Lock });

    public int BestGearsetItemLevel { get; } = Gearsets.Count == 0 ? 0 : Gearsets.Max(g => g.ItemLevel);
}

/// <summary>Decides what should happen to a stack, and why. This is the only place that makes such decisions.</summary>
public static class Advisor
{
    private const double FullMarginItemLevel = 500;

    internal const string NoPriceYet = "Market price not checked yet";

    public static Verdict Evaluate(ItemStack stack, MarketQuote? quote, CleanupSettings settings, AdvisorContext context)
    {
        var rule = settings.Rules.Find(stack.Def.Id, stack.IsHq);
        var group = settings.Rules.FindGroup(stack);
        var (protections, spare) = Protect(stack, rule, group, settings, context);
        var price = stack.CanListOnMarket ? PriceAdvisor.Suggest(stack, quote, settings.Market) : null;
        if (price is not null && rule is { MinUnitPrice: > 0 } && price.UnitPrice < rule.MinUnitPrice)
            price = new PriceSuggestion(rule.MinUnitPrice, "your minimum price");

        var verdict = new Verdict
        {
            Stack = stack,
            Action = CleanupAction.Keep,
            Reason = string.Empty,
            Protections = protections,
            Tips = Tips(stack, rule is null ? spare : null, settings, context),
            Spare = rule is null ? spare : null,
            IsPastEndgame = settings is { ReleaseSpareGear: true, ReleaseOutgrownGear: false } && IsPastEndgame(stack.Def, context) && protections.Count > 0
                && protections.TrueForAll(p => p.Kind is ProtectionKind.Rarity or ProtectionKind.UniqueUntradable or ProtectionKind.Upgrade or ProtectionKind.Leveling or ProtectionKind.ItemLevel),
            Rule = rule,
            Group = group,
            Quote = quote,
            Price = price,
            VendorTotal = stack.VendorUnitPrice * stack.Quantity,
            MarketTotal = price is null ? null : PriceAdvisor.Net(price.UnitPrice, stack.Quantity, settings.Market),
        };

        var (action, reason) = protections.FirstOrDefault(p => p.IsHard) is { } hard
            ? (CleanupAction.Keep, hard.Text)
            : rule is not null
                ? ApplyRule(verdict, rule, context)
                : protections.Count > 0
                    ? (CleanupAction.Keep, protections[0].Text)
                    : group is not null
                        ? ApplyGroup(verdict, group, settings, context)
                        : Automatic(verdict, settings, context);

        return verdict with { Action = action, Reason = reason };
    }

    private static (CleanupAction Action, string Reason) ApplyRule(Verdict verdict, ItemRule rule, AdvisorContext context)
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
            RuleAction.Deliver when !stack.CanDeliver => (CleanupAction.Keep, "Your Grand Company does not take this"),
            RuleAction.Deliver when !context.CanDeliver => (CleanupAction.Keep, "Expert delivery needs the rank of Sergeant Second Class"),
            RuleAction.Deliver => (CleanupAction.Deliver, "Your rule: always hand in for seals"),
            RuleAction.Desynth when !stack.CanDesynth => (CleanupAction.Keep, "Cannot be desynthesized"),
            RuleAction.Desynth when !context.DesynthSkills.ContainsKey(stack.Def.DesynthJobId) => (CleanupAction.Keep, "You cannot desynthesize this yet"),
            RuleAction.Desynth => (CleanupAction.Desynth, "Your rule: always desynthesize"),
            _ => (CleanupAction.Keep, "Locked by you"),
        };
    }

    /// <summary>
    /// Group rules decide what happens, but unlike a rule for one item they never give away something valuable. Nobody has every item in
    /// mind that a group covers.
    /// </summary>
    private static (CleanupAction Action, string Reason) ApplyGroup(Verdict verdict, GroupRule group, CleanupSettings settings, AdvisorContext context)
    {
        var (action, reason) = ApplyRule(verdict, new ItemRule { Action = group.Action }, context);
        if (action == CleanupAction.Keep)
            return (action, reason);

        if (action == CleanupAction.Market)
        {
            return verdict.MarketTotal < settings.Market.MinimumProfit
                ? (CleanupAction.Keep, "Your group rule says market, but it is worth too little for a slot")
                : (action, "Your group rule: always list on the market");
        }

        if (verdict.Stack.CanListOnMarket && verdict.Quote is null)
            return (CleanupAction.Keep, NoPriceYet);
        if (verdict.Stack.CanListOnMarket && !verdict.Quote!.IsKnown)
            return (CleanupAction.Keep, "No price information available");
        return TooValuable(verdict, settings) is { } value
            ? (CleanupAction.Keep, value)
            : (action, reason.Replace("Your rule", "Your group rule", StringComparison.Ordinal));
    }

    /// <summary>Why something should not go anywhere but the market, or null when it may.</summary>
    private static string? TooValuable(Verdict verdict, CleanupSettings settings, string? marketObstacle = null)
    {
        var least = Math.Max(settings.VendorGuard, verdict.VendorTotal * settings.Market.VendorAdvantage);
        if (verdict.MarketTotal is > 0 and var marketTotal && marketTotal >= least)
        {
            return marketObstacle is null
                ? $"Worth about {marketTotal:N0} gil on the market"
                : $"Worth about {marketTotal:N0} gil on the market, but {marketObstacle}";
        }

        // Without sales at home, a single bait listing there would make a valuable item look worthless.
        return verdict.Quote is { } quote && PriceAdvisor.ValueElsewhere(verdict.Stack, quote, settings.Market) is { } elsewhere && elsewhere >= least
            ? $"Worth about {elsewhere:N0} gil on other worlds, but rarely sells here"
            : null;
    }

    private static (CleanupAction Action, string Reason) Automatic(Verdict verdict, CleanupSettings settings, AdvisorContext context)
    {
        var stack = verdict.Stack;
        var policy = settings.PolicyFor(stack.Def.Kind);
        if (policy is { Vendor: false, Market: false, Discard: false, Deliver: false, Desynth: false })
            return (CleanupAction.Keep, $"{stack.Def.Kind.Label()} are left alone");

        if (stack.CanListOnMarket && verdict.Quote is null)
            return (CleanupAction.Keep, NoPriceYet);
        if (stack.CanListOnMarket && !verdict.Quote!.IsKnown)
            return (CleanupAction.Keep, "No price information available");

        var market = settings.Market;
        var marketTotal = verdict.MarketTotal ?? 0;
        var beatsVendor = marketTotal > 0 && marketTotal >= verdict.VendorTotal * market.VendorAdvantage;
        string? marketObstacle = null;

        var canVendor = policy.Vendor && stack.CanSellToVendor;
        var canDeliver = policy.Deliver && stack.CanDeliver && context.CanDeliver;
        var canDesynth = policy.Desynth && stack.CanDesynth && WorthDesynthesizing(stack.Def, settings, context);
        var sealsWorth = canDeliver ? stack.Def.ExpertDeliverySeals * (double)settings.GilPerSeal : 0;

        if (policy.Market && beatsVendor && marketTotal >= market.MinimumProfit && marketTotal >= sealsWorth)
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

        if (canVendor || canDeliver || canDesynth)
        {
            if (TooValuable(verdict, settings, marketObstacle) is { } value)
                return (CleanupAction.Keep, value);

            // Desynthesis has to be switched on, so it goes first until experience shows that something else brings more.
            if (canDesynth)
            {
                var alternative = Math.Max(canVendor ? verdict.VendorTotal : 0, sealsWorth);
                var materials = settings is { DesynthWhenWorthIt: true, DesynthOnlyForSkill: false } ? context.DesynthValue(stack.Def) : null;
                if (materials is null)
                    return (CleanupAction.Desynth, "Can be desynthesized for materials");
                if (materials >= alternative)
                    return (CleanupAction.Desynth, $"Its materials usually bring about {materials:N0} gil");
                if (!canVendor && !canDeliver)
                    return (CleanupAction.Keep, "Its materials are not worth it");
            }

            if (canDeliver && (!canVendor || sealsWorth > verdict.VendorTotal))
                return (CleanupAction.Deliver, $"Your Grand Company pays {stack.Def.ExpertDeliverySeals:N0} seals");
            return (CleanupAction.Vendor, VendorReason(stack, marketTotal, verdict.VendorTotal, beatsVendor));
        }

        if (policy.Discard && stack.CanDiscard && !stack.CanSellToVendor && !stack.CanListOnMarket)
            return (CleanupAction.Discard, "Nobody buys this");

        return (CleanupAction.Keep, marketObstacle is null ? "Not worth selling" : $"Could be listed, but {marketObstacle}");
    }

    private static bool WorthDesynthesizing(ItemDef def, CleanupSettings settings, AdvisorContext context) =>
        context.DesynthSkills.TryGetValue(def.DesynthJobId, out var skill)
        && (!settings.DesynthOnlyForSkill || skill < def.ItemLevel + AdvisorContext.DesynthSkillMargin);

    /// <summary>
    /// Holds back what the player always wants to have. Needs all stacks at once, as one item may be spread over several.
    /// Stacks that stay anyway count first, then high quality ones, then the smallest.
    /// </summary>
    public static List<Verdict> Reserve(IReadOnlyList<Verdict> verdicts, ItemRules rules)
    {
        var result = verdicts.ToList();
        foreach (var (itemId, amount) in rules.KeepAtLeast)
        {
            var missing = amount;
            var stacks = result.Index()
                .Where(e => e.Item.Stack.Def.Id == itemId)
                .OrderBy(e => e.Item.Action == CleanupAction.Keep ? 0 : 1)
                .ThenByDescending(e => e.Item.Stack.IsHq)
                .ThenBy(e => e.Item.Stack.Quantity)
                .ToList();
            foreach (var (index, verdict) in stacks)
            {
                if (missing <= 0)
                    break;

                var held = Math.Min(missing, verdict.Stack.Quantity);
                missing -= held;
                if (verdict.Action == CleanupAction.Keep)
                    continue;

                result[index] = held == verdict.Stack.Quantity
                    ? verdict with { Action = CleanupAction.Keep, Reason = $"You always keep {amount:N0} of these" }
                    : verdict with { Reserved = held, Reason = $"{verdict.Reason}, {held:N0} stay" };
            }
        }

        return result;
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

    private static (List<Protection> Protections, string? Spare) Protect(ItemStack stack, ItemRule? rule, GroupRule? group, CleanupSettings settings, AdvisorContext context)
    {
        var def = stack.Def;
        var list = new List<Protection>();
        var checksUse = ChecksUse(stack, settings);
        var outgrown = IsReleased(stack, settings, context);

        void Add(ProtectionKind kind, string text) => list.Add(new Protection(kind, text));

        var isReplaceable = !outgrown && IsReplaceable(stack, settings, context);
        var hasLetGo = false;
        string? spare = null;

        // What would hold anything else back does not count for gear that is easy to come by again.
        void AddUnless(bool isReleased, ProtectionKind kind, string text)
        {
            if (isReleased)
                hasLetGo = true;
            else
                Add(kind, text);
        }

        if (rule?.Action == RuleAction.Lock)
            Add(ProtectionKind.Locked, "Locked by you");
        if (group?.Action == RuleAction.Lock)
            Add(ProtectionKind.Locked, "Locked by one of your group rules");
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
            var upgrade = settings.KeepUpgrades ? checksUse ? GearUse.FindUpgrade(def, context)?.Name : FindUpgrade(def, context) : null;
            var growth = settings.LevelingRange <= 0 ? null
                : checksUse ? GearUse.FindGrowth(def, context, settings.LevelingRange)
                : FindGrowth(def, context, settings.LevelingRange);
            if (!isReplaceable)
            {
                if (upgrade is not null)
                    Add(ProtectionKind.Upgrade, $"Upgrade for {(checksUse ? "your " : string.Empty)}{upgrade} (item level {def.ItemLevel})");
                if (growth is not null)
                    Add(ProtectionKind.Leveling, $"Your {growth.Name} can wear this at level {def.EquipLevel}");
            }
            else if (context.NeedsFor(settings.Rules).Find(stack, LevelsAhead(def, settings), n => IsWorthKeeping(stack, n, settings)) is { } need)
            {
                Add(
                    need.IsWearable ? ProtectionKind.Upgrade : ProtectionKind.Leveling,
                    !need.IsWearable ? $"The best you have for your {need.Job.Name} at level {def.EquipLevel}"
                    : need.HasSet ? $"The best you have for your {need.Job.Name}"
                    : $"Your {need.Job.Name} has no gear set and may need this");
            }
            else
            {
                spare = WhySpare(stack, settings, isBetterThanSet: upgrade is not null || growth is not null);

                // The option for outgrown gear would have kept blue gear that some job may want much later.
                hasLetGo = upgrade is not null || growth is not null || IsPastEndgame(def, context);
            }

            // Whoever names item levels or a rarity in a group rule has already thought about them.
            if (!outgrown && settings.KeepItemLevelMargin > 0 && group is not { MaxItemLevel: > 0 } && context.BestGearsetItemLevel > 0
                && def.ItemLevel > context.BestGearsetItemLevel - ItemLevelMargin(settings, context))
                AddUnless(isReplaceable, ProtectionKind.ItemLevel, $"Item level {def.ItemLevel} is close to your best gear");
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
        if (settings.KeepQuestItems && context.QuestItems.Contains(def.Id))
            Add(ProtectionKind.QuestItem, "One of your quests asks for it");
        if (context.WantedItems.Contains(def.Id))
            Add(ProtectionKind.Wanted, "Another plugin still needs it");
        if (settings.KeepCollectables && stack.IsCollectable)
            Add(ProtectionKind.Collectable, "Collectable, better turned in");
        if (!(outgrown && def.EffectiveRarity <= GearUse.HighestRarity) && settings.KeepRarity > 0 && group is not { Rarity: > 0 } && def.EffectiveRarity >= settings.KeepRarity)
            AddUnless(isReplaceable && def.EffectiveRarity == GearUse.HighestRarity, ProtectionKind.Rarity, "Rare item");
        if (!outgrown && settings.KeepUniqueUntradable && def is { Unique: true, Untradable: true })
            AddUnless(isReplaceable, ProtectionKind.UniqueUntradable, "Unique and untradable, hard to replace");

        return (list, list.Count == 0 && hasLetGo ? spare : null);
    }

    /// <summary>
    /// True for gear below the level cap that is easy to come by again, so that only the best pieces are worth their slot. Like everything
    /// about spare gear, this is only about what the player carries.
    /// </summary>
    private static bool IsReplaceable(ItemStack stack, CleanupSettings settings, AdvisorContext context) =>
        settings.ReleaseSpareGear && stack.Area is (BagArea.Inventory or BagArea.Armoury) && stack.Def.EquipLevel < context.LevelCap
        && (stack.Def.CanBeEarnedAgain || (settings.ReleaseOutgrownGear && IsPastEndgame(stack.Def, context)));

    /// <summary>Blue gear takes longer to get back, so the best piece stays for whenever a job gets there.</summary>
    private static int LevelsAhead(ItemDef def, CleanupSettings settings) => def.CanBeEarnedAgain ? settings.LevelingRange : int.MaxValue / 2;

    /// <summary>Blue gear that was the best there was until the next expansion came along.</summary>
    private static bool IsPastEndgame(ItemDef def, AdvisorContext context) =>
        def is { IsGear: true, EffectiveRarity: 3, EquipLevel: >= 50, ArmoireStorable: false } && def.EquipLevel % 10 == 0 && def.EquipLevel < context.LevelCap;

    /// <summary>Without a gear set, nobody can tell what a job wears, so its best pieces stay whatever their level.</summary>
    private static bool IsWorthKeeping(ItemStack stack, GearNeed need, CleanupSettings settings) =>
        !stack.Def.CanBeEarnedAgain
        || (need.IsWearable ? settings.KeepUpgrades : settings.LevelingRange > 0)
        && ((need.IsWearable && !need.HasSet) || (stack.Def.EquipLevel >= settings.SpareGearLevel && !IsSoldForGil(stack)));

    /// <summary>Vendors only ever sell normal quality.</summary>
    private static bool IsSoldForGil(ItemStack stack) => stack.Def.SoldForGil && !stack.IsHq;

    private static string WhySpare(ItemStack stack, CleanupSettings settings, bool isBetterThanSet) => stack.Def switch
    {
        _ when !isBetterThanSet => "Spare gear: no job of yours needs it",
        { EquipLevel: var level } when level < settings.SpareGearLevel => $"Spare gear: level {level} gear is quickly outgrown",
        _ when IsSoldForGil(stack) => "Spare gear: vendors sell this for gil",
        _ => "Spare gear: you have something better for every job that can wear it",
    };

    /// <summary>
    /// Item levels are much closer together at low levels. With the same margin everywhere, nothing from the last twenty levels would ever go.
    /// </summary>
    private static int ItemLevelMargin(CleanupSettings settings, AdvisorContext context) =>
        (int)Math.Ceiling(settings.KeepItemLevelMargin * Math.Min(1, context.BestGearsetItemLevel / FullMarginItemLevel));

    /// <summary>Only what the player carries. Whatever is stored away was put there on purpose.</summary>
    private static bool ChecksUse(ItemStack stack, CleanupSettings settings) =>
        settings.ReleaseOutgrownGear && stack.Def.IsGear && stack.Area is (BagArea.Inventory or BagArea.Armoury);

    private static bool IsReleased(ItemStack stack, CleanupSettings settings, AdvisorContext context) =>
        ChecksUse(stack, settings) && stack.Gearsets.Count == 0 && GearUse.IsOutgrown(stack.Def, context);

    /// <summary>Finds a gear set that would gain item level from this piece on a job that can wear it right now.</summary>
    private static string? FindUpgrade(ItemDef def, AdvisorContext context) =>
        FindBetter(def, context, job => def.EquipLevel <= job.Level)?.Gearset.Name
        ?? GearUse.FindWithoutGearset(def, context, job => def.EquipLevel <= job.Level)?.Name;

    /// <summary>Finds a job that is still leveling and can wear this soon.</summary>
    private static JobInfo? FindGrowth(ItemDef def, AdvisorContext context, int levels) =>
        FindBetter(def, context, job => def.EquipLevel > job.Level && def.EquipLevel <= job.Level + levels)?.Job
        ?? GearUse.FindWithoutGearset(def, context, job => def.EquipLevel > job.Level && def.EquipLevel <= job.Level + levels);

    private static (GearsetInfo Gearset, JobInfo Job)? FindBetter(ItemDef def, AdvisorContext context, Func<JobInfo, bool> hasLevel)
    {
        if (def.Slot is not { } slot)
            return null;

        foreach (var gearset in context.Gearsets)
        {
            if (!context.Jobs.TryGetValue(gearset.JobId, out var job) || !def.Suits(job) || !hasLevel(job))
                continue;

            if (!gearset.SlotItemLevels.TryGetValue(slot, out var current))
            {
                // An empty off-hand usually means the main hand occupies both.
                if (slot == GearSlot.OffHand)
                    continue;
                current = 0;
            }

            // With only one ring in a gear set, there is room for another.
            if (slot == GearSlot.Ring && gearset.Items.Count(i => i.Slot == slot) == 1)
                current = 0;

            if (def.ItemLevel > current)
                return (gearset, job);
        }

        return null;
    }

    private static List<string> Tips(ItemStack stack, string? spare, CleanupSettings settings, AdvisorContext context)
    {
        var tips = new List<string>();
        if (spare is not null)
            tips.Add(spare);
        if (IsReleased(stack, settings, context))
            tips.Add("Not in a gear set, and all your jobs that can wear it have something at least as good");
        if (stack.Def is { Marketable: true, IsGear: true } && !stack.CanListOnMarket)
            tips.Add("Has been worn, so it can no longer be listed on the market");
        return tips;
    }
}
