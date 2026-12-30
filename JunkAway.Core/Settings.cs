namespace JunkAway.Core;

/// <summary>Stored by number, so new values go to the end.</summary>
public enum CleanupAction
{
    Keep,
    Vendor,
    Market,
    Discard,

    /// <summary>Hand over to the Grand Company for seals.</summary>
    Deliver,
    Desynth,

    /// <summary>Take the materia out of fully spiritbound gear. The gear itself stays.</summary>
    Extract,
}

/// <summary>What the player wants to happen with one specific item. Stored by number, so new values go to the end.</summary>
public enum RuleAction
{
    Lock,
    Vendor,
    Market,
    Discard,
    Deliver,
    Desynth,
}

public sealed class ItemRule
{
    public RuleAction Action { get; set; }

    /// <summary>Never list below this unit price. Zero means no floor.</summary>
    public int MinUnitPrice { get; set; }
}

/// <summary>What the player wants to happen with everything that meets all of the given conditions.</summary>
public sealed class GroupRule
{
    public const int HighestItemLevel = 9999;

    public RuleAction Action { get; set; }

    public bool Enabled { get; set; } = true;

    public bool OnlyGear { get; set; }

    public ItemKind? Kind { get; set; }

    /// <summary>Part of the item's name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Exactly this rarity, or zero for any.</summary>
    public int Rarity { get; set; }

    /// <summary>Lowest item level, or zero for any.</summary>
    public int MinItemLevel { get; set; }

    /// <summary>Highest item level, or zero for any.</summary>
    public int MaxItemLevel { get; set; }

    public bool? Hq { get; set; }

    /// <summary>Without any condition, a rule would cover everything the player owns. That is never what a half-finished rule means.</summary>
    public bool HasConditions =>
        this.OnlyGear || this.Kind is not null || this.Name.Trim().Length > 0 || this.Rarity > 0 || this.MinItemLevel > 0 || this.MaxItemLevel > 0 || this.Hq is not null;

    public bool Matches(ItemStack stack)
    {
        var def = stack.Def;
        return this.Enabled
            && this.HasConditions
            && (!this.OnlyGear || def.IsGear)
            && (this.Kind is null || def.Kind == this.Kind)
            && (this.Name.Trim().Length == 0 || def.Name.Contains(this.Name.Trim(), StringComparison.CurrentCultureIgnoreCase))
            && (this.Rarity == 0 || def.EffectiveRarity == this.Rarity)
            && (this.MinItemLevel == 0 || def.ItemLevel >= this.MinItemLevel)
            && (this.MaxItemLevel == 0 || def.ItemLevel <= this.MaxItemLevel)
            && (this.Hq is null || stack.IsHq == this.Hq);
    }

    /// <summary>True when both ask for the same thing, whether switched on or not.</summary>
    public bool IsSameAs(GroupRule other) =>
        (this.Action, this.OnlyGear, this.Kind, this.Name.Trim(), this.Rarity, this.MinItemLevel, this.MaxItemLevel, this.Hq)
        == (other.Action, other.OnlyGear, other.Kind, other.Name.Trim(), other.Rarity, other.MinItemLevel, other.MaxItemLevel, other.Hq);
}

/// <summary>Player rules by item. Locks cover both qualities, everything else only the exact quality it was set on.</summary>
public sealed class ItemRules
{
    public const uint HqOffset = 1_000_000;

    public const int MaxAmountToKeep = 99_999;

    public Dictionary<uint, ItemRule> Entries { get; set; } = [];

    /// <summary>Amounts that always stay with the player, by item. Both qualities count together.</summary>
    public Dictionary<uint, int> KeepAtLeast { get; set; } = [];

    /// <summary>Rules for many items at once. The first match counts, and a rule for the item itself always comes before them.</summary>
    public List<GroupRule> Groups { get; set; } = [];

    public static uint Key(uint itemId, bool hq) => hq ? itemId + HqOffset : itemId;

    public static (uint ItemId, bool Hq) Split(uint key) => key >= HqOffset ? (key - HqOffset, true) : (key, false);

    public bool IsLocked(uint itemId) =>
        (this.Entries.TryGetValue(Key(itemId, false), out var nq) && nq.Action == RuleAction.Lock)
        || (this.Entries.TryGetValue(Key(itemId, true), out var hq) && hq.Action == RuleAction.Lock);

    /// <summary>The group rule that applies, or null when none does or the item has a rule of its own.</summary>
    public GroupRule? FindGroup(ItemStack stack) =>
        this.Find(stack.Def.Id, stack.IsHq) is null ? this.Groups.Find(g => g.Matches(stack)) : null;

    /// <summary>True when the item is locked, by itself or as part of a group.</summary>
    public bool IsLocked(ItemStack stack) => this.IsLocked(stack.Def.Id) || this.FindGroup(stack)?.Action == RuleAction.Lock;

    public ItemRule? Find(uint itemId, bool hq)
    {
        if (this.IsLocked(itemId))
            return new ItemRule { Action = RuleAction.Lock };

        return this.Entries.GetValueOrDefault(Key(itemId, hq));
    }

    public int AmountToKeep(uint itemId) => this.KeepAtLeast.GetValueOrDefault(itemId);

    public void SetAmountToKeep(uint itemId, int amount)
    {
        if (amount > 0)
            this.KeepAtLeast[itemId] = Math.Min(amount, MaxAmountToKeep);
        else
            this.KeepAtLeast.Remove(itemId);
    }

    /// <summary>Sets or, with null, clears the rule for an item.</summary>
    public void Set(uint itemId, bool hq, RuleAction? action)
    {
        if (action == RuleAction.Lock)
        {
            this.Entries.Remove(Key(itemId, true));
            this.Entries[Key(itemId, false)] = new ItemRule { Action = RuleAction.Lock };
            return;
        }

        if (this.IsLocked(itemId))
        {
            this.Entries.Remove(Key(itemId, false));
            this.Entries.Remove(Key(itemId, true));
        }

        var key = Key(itemId, hq);
        if (action is null)
        {
            this.Entries.Remove(key);
            return;
        }

        if (this.Entries.TryGetValue(key, out var existing))
            existing.Action = action.Value;
        else
            this.Entries[key] = new ItemRule { Action = action.Value };
    }

    /// <summary>Removes many rules at once. An amount to keep goes along with the last rule of its item.</summary>
    /// <returns>What was removed, for <see cref="Restore"/>.</returns>
    public ItemRules Remove(IEnumerable<uint> keys)
    {
        var removed = new ItemRules();
        var items = new HashSet<uint>();
        foreach (var key in keys.ToList())
        {
            items.Add(Split(key).ItemId);
            if (this.Entries.Remove(key, out var rule))
                removed.Entries[key] = rule;
        }

        foreach (var itemId in items)
        {
            var hasRule = this.Entries.ContainsKey(Key(itemId, false)) || this.Entries.ContainsKey(Key(itemId, true));
            if (!hasRule && this.KeepAtLeast.Remove(itemId, out var amount))
                removed.KeepAtLeast[itemId] = amount;
        }

        return removed;
    }

    /// <summary>Brings removed rules back, except where the player has decided something else in the meantime.</summary>
    public void Restore(ItemRules removed)
    {
        // A lock covers both qualities, so whether an item is taken has to be known before anything is added.
        var taken = this.Entries.Keys.Select(key => Split(key).ItemId).ToHashSet();
        foreach (var (key, rule) in removed.Entries)
        {
            var itemId = Split(key).ItemId;
            if (rule.Action == RuleAction.Lock ? !taken.Contains(itemId) : !this.IsLocked(itemId))
                this.Entries.TryAdd(key, rule);
        }

        foreach (var (itemId, amount) in removed.KeepAtLeast)
            this.KeepAtLeast.TryAdd(itemId, amount);
    }
}

/// <summary>What may happen automatically to a family of items that has no rule of its own.</summary>
public sealed class KindPolicy
{
    public bool Vendor { get; set; }

    public bool Market { get; set; }

    public bool Discard { get; set; }

    /// <summary>Only has an effect on gear.</summary>
    public bool Deliver { get; set; }

    /// <summary>Only has an effect on gear.</summary>
    public bool Desynth { get; set; }
}

public enum UndercutMode
{
    Gil,
    Percent,
    Match,
}

public sealed class MarketSettings
{
    public UndercutMode UndercutMode { get; set; } = UndercutMode.Gil;

    public int UndercutGil { get; set; } = 1;

    public float UndercutPercent { get; set; } = 1f;

    /// <summary>Listings below this share of the average sale price are treated as bait and not followed.</summary>
    public int LowballPercent { get; set; } = 50;

    /// <summary>Never ask more than this share of the average sale price.</summary>
    public int CeilingPercent { get; set; } = 200;

    /// <summary>Market tax taken from the seller.</summary>
    public int TaxPercent { get; set; } = 5;

    /// <summary>Smallest payout, after tax, that makes a listing worth a retainer slot.</summary>
    public int MinimumProfit { get; set; } = 2000;

    /// <summary>The market has to beat the vendor by this factor.</summary>
    public float VendorAdvantage { get; set; } = 1.5f;

    /// <summary>Units sold per day on the home world, on average.</summary>
    public float MinimumDailySales { get; set; } = 0.3f;

    /// <summary>Older prices are shown, but not acted upon automatically.</summary>
    public int MaxDataAgeHours { get; set; } = 72;

    public int ListingStackSize { get; set; } = 99;

    public int MaxListingsPerItem { get; set; } = 2;

    /// <summary>When updating prices, listings that would have to drop by more than this are left for the player to decide.</summary>
    public int MaxPriceDropPercent { get; set; } = 50;
}

public sealed class CleanupSettings
{
    public ItemRules Rules { get; set; } = new();

    public Dictionary<ItemKind, KindPolicy> Policies { get; set; } = [];

    public MarketSettings Market { get; set; } = new();

    public bool IncludeArmoury { get; set; } = true;

    /// <summary>Lets go of blue, unique and high level gear too, once no job of the player gains anything from it.</summary>
    public bool ReleaseOutgrownGear { get; set; }

    /// <summary>When off, only the exact quality stored in the gear set is protected.</summary>
    public bool ProtectGearsetAnyQuality { get; set; } = true;

    public bool KeepMelded { get; set; } = true;

    public bool KeepSpiritbound { get; set; } = true;

    public bool KeepUnlearned { get; set; } = true;

    public bool KeepUpgrades { get; set; } = true;

    public bool KeepQuestItems { get; set; } = true;

    public bool KeepArmoire { get; set; } = true;

    public bool KeepPersonalized { get; set; } = true;

    public bool KeepUniqueUntradable { get; set; } = true;

    public bool KeepExchangeCurrency { get; set; } = true;

    public bool KeepCollectables { get; set; } = true;

    /// <summary>Items of this rarity or better are kept. 2 is green, 3 is blue, 4 is relic.</summary>
    public int KeepRarity { get; set; } = 3;

    /// <summary>Gear within this many item levels of the best gear set is kept.</summary>
    public int KeepItemLevelMargin { get; set; } = 50;

    /// <summary>Keep gear that a job with a gear set can wear within this many levels. Zero turns it off.</summary>
    public int LevelingRange { get; set; } = 5;

    /// <summary>
    /// Below the level cap, keep only the gear that a job would really put on, and not everything that is better than what it wears.
    /// </summary>
    public bool ReleaseSpareGear { get; set; } = true;

    /// <summary>Spare gear below this level is not kept for anyone with a gear set, as it is outgrown within hours.</summary>
    public int SpareGearLevel { get; set; } = 50;

    /// <summary>Refuse to vendor anything automatically that would earn at least this much on the market.</summary>
    public int VendorGuard { get; set; } = 5000;

    /// <summary>What a company seal is worth to the player, to compare deliveries with vendor prices.</summary>
    public float GilPerSeal { get; set; } = 1;

    /// <summary>Leave gear alone that can no longer raise the desynthesis skill.</summary>
    public bool DesynthOnlyForSkill { get; set; }

    /// <summary>Once enough results are known, desynthesize only what brings more that way.</summary>
    public bool DesynthWhenWorthIt { get; set; } = true;

    public static bool IsGearKind(ItemKind kind) => kind is ItemKind.Weapon or ItemKind.Tool or ItemKind.Armor or ItemKind.Accessory;

    /// <summary>Settings from before deliveries existed get the same default as new ones.</summary>
    public void EnableDeliveries()
    {
        foreach (var (kind, policy) in this.Policies)
            policy.Deliver |= IsGearKind(kind) && policy.Vendor;
    }

    public KindPolicy PolicyFor(ItemKind kind)
    {
        if (!this.Policies.TryGetValue(kind, out var policy))
            this.Policies[kind] = policy = DefaultPolicy(kind);

        return policy;
    }

    public static KindPolicy DefaultPolicy(ItemKind kind) => kind switch
    {
        _ when IsGearKind(kind) => new() { Vendor = true, Market = true, Deliver = true },
        ItemKind.Treasure => new() { Vendor = true },
        ItemKind.Furnishing or ItemKind.Minion or ItemKind.Orchestrion or ItemKind.Dye => new() { Market = true },
        _ => new(),
    };
}
