namespace JunkAway.Core;

public enum CleanupAction
{
    Keep,
    Vendor,
    Market,
    Discard,
}

/// <summary>What the player wants to happen with one specific item.</summary>
public enum RuleAction
{
    Lock,
    Vendor,
    Market,
    Discard,
}

public sealed class ItemRule
{
    public RuleAction Action { get; set; }

    /// <summary>Never list below this unit price. Zero means no floor.</summary>
    public int MinUnitPrice { get; set; }
}

/// <summary>Player rules by item. Locks cover both qualities, everything else only the exact quality it was set on.</summary>
public sealed class ItemRules
{
    public const uint HqOffset = 1_000_000;

    public Dictionary<uint, ItemRule> Entries { get; set; } = [];

    public static uint Key(uint itemId, bool hq) => hq ? itemId + HqOffset : itemId;

    public static (uint ItemId, bool Hq) Split(uint key) => key >= HqOffset ? (key - HqOffset, true) : (key, false);

    public bool IsLocked(uint itemId) =>
        (this.Entries.TryGetValue(Key(itemId, false), out var nq) && nq.Action == RuleAction.Lock)
        || (this.Entries.TryGetValue(Key(itemId, true), out var hq) && hq.Action == RuleAction.Lock);

    public ItemRule? Find(uint itemId, bool hq)
    {
        if (this.IsLocked(itemId))
            return new ItemRule { Action = RuleAction.Lock };

        return this.Entries.GetValueOrDefault(Key(itemId, hq));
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
}

/// <summary>What may happen automatically to a family of items that has no rule of its own.</summary>
public sealed class KindPolicy
{
    public bool Vendor { get; set; }

    public bool Market { get; set; }

    public bool Discard { get; set; }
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

    /// <summary>When off, only the exact quality stored in the gear set is protected.</summary>
    public bool ProtectGearsetAnyQuality { get; set; } = true;

    public bool KeepMelded { get; set; } = true;

    public bool KeepSpiritbound { get; set; } = true;

    public bool KeepUnlearned { get; set; } = true;

    public bool KeepUpgrades { get; set; } = true;

    public bool KeepArmoire { get; set; } = true;

    public bool KeepPersonalized { get; set; } = true;

    public bool KeepUniqueUntradable { get; set; } = true;

    public bool KeepExchangeCurrency { get; set; } = true;

    public bool KeepCollectables { get; set; } = true;

    /// <summary>Items of this rarity or better are kept. 2 is green, 3 is blue, 4 is relic.</summary>
    public int KeepRarity { get; set; } = 3;

    /// <summary>Gear within this many item levels of the best gear set is kept.</summary>
    public int KeepItemLevelMargin { get; set; } = 50;

    /// <summary>Refuse to vendor anything automatically that would earn at least this much on the market.</summary>
    public int VendorGuard { get; set; } = 5000;

    public KindPolicy PolicyFor(ItemKind kind)
    {
        if (!this.Policies.TryGetValue(kind, out var policy))
            this.Policies[kind] = policy = DefaultPolicy(kind);

        return policy;
    }

    public static KindPolicy DefaultPolicy(ItemKind kind) => kind switch
    {
        ItemKind.Weapon or ItemKind.Tool or ItemKind.Armor or ItemKind.Accessory => new() { Vendor = true, Market = true },
        ItemKind.Treasure => new() { Vendor = true },
        ItemKind.Furnishing or ItemKind.Minion or ItemKind.Orchestrion or ItemKind.Dye => new() { Market = true },
        _ => new(),
    };
}
