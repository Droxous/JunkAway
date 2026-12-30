namespace JunkAway.Core;

/// <summary>Broad item families. Used for clean-up policies as well as for organizing.</summary>
public enum ItemKind
{
    Weapon,
    Tool,
    Armor,
    Accessory,
    SoulCrystal,
    Food,
    Medicine,
    Materia,
    Material,
    Ingredient,
    Crystal,
    Dye,
    Furnishing,
    Gardening,
    Minion,
    Card,
    Orchestrion,
    FishingTackle,
    VesselPart,
    Seasonal,
    Treasure,
    Outfit,
    Currency,
    Misc,
}

public enum JobRole
{
    None,
    Tank,
    Healer,
    Melee,
    Ranged,
    Caster,
    Crafter,
    Gatherer,
}

/// <summary>Physical storage areas the plugin works with.</summary>
public enum BagArea
{
    Inventory,
    Armoury,
    Equipped,

    /// <summary>Saddlebag or retainer.</summary>
    Storage,
}

/// <summary>Order matches the slot order of the game's gear sets, so values double as indices there.</summary>
public enum GearSlot
{
    MainHand = 0,
    OffHand = 1,
    Head = 2,
    Body = 3,
    Hands = 4,
    Waist = 5,
    Legs = 6,
    Feet = 7,
    Ears = 8,
    Neck = 9,
    Wrists = 10,
    Ring = 11,
    SoulCrystal = 13,
}

public sealed record JobInfo(uint Id, string Abbreviation, string Name, JobRole Role, int Priority, int Level)
{
    public ulong Mask => 1UL << (int)this.Id;

    public MainStats MainStat { get; init; }

    /// <summary>The class this job grew out of, which is the job itself for everything that never was a class.</summary>
    public uint BaseClass { get; init; } = Id;

    /// <summary>The game groups jobs in bands of its UI priority column, which also covers crafters and gatherers.</summary>
    public static JobRole RoleFromPriority(int uiPriority) => uiPriority switch
    {
        >= 1 and <= 10 => JobRole.Tank,
        >= 11 and <= 20 => JobRole.Healer,
        >= 21 and <= 30 => JobRole.Melee,
        >= 31 and <= 40 => JobRole.Ranged,
        >= 41 and <= 50 => JobRole.Caster,
        >= 101 and <= 200 => JobRole.Crafter,
        >= 201 and <= 300 => JobRole.Gatherer,
        _ => JobRole.None,
    };
}

/// <summary>Static data about an item, independent of any particular stack.</summary>
public sealed record ItemDef
{
    public required uint Id { get; init; }

    public required string Name { get; init; }

    public uint IconId { get; init; }

    public ItemKind Kind { get; init; } = ItemKind.Misc;

    public uint UiCategory { get; init; }

    public string UiCategoryName { get; init; } = string.Empty;

    /// <summary>Sort position of the UI category, as used by the game's own menus.</summary>
    public int UiCategoryOrder { get; init; }

    public int Rarity { get; init; } = 1;

    public int ItemLevel { get; init; }

    public int EquipLevel { get; init; }

    public GearSlot? Slot { get; init; }

    /// <summary>Bit per ClassJob row id that may equip this item.</summary>
    public ulong JobMask { get; init; }

    /// <summary>None for gear that raises nothing in particular, which is all the same to everyone.</summary>
    public MainStats Stats { get; init; }

    /// <summary>True when a vendor sells it for gil.</summary>
    public bool SoldForGil { get; init; }

    /// <summary>What a vendor pays for one normal quality item.</summary>
    public uint VendorPrice { get; init; }

    public int StackSize { get; init; } = 1;

    public bool Marketable { get; init; }

    public bool Untradable { get; init; }

    public bool Unique { get; init; }

    public bool Indisposable { get; init; }

    public bool ArmoireStorable { get; init; }

    /// <summary>Spent at exchange vendors, for example tokens, scrips turn-ins and upgrade materials.</summary>
    public bool ExchangeCurrency { get; init; }

    /// <summary>Grand Company seals paid for one of these through expert delivery, or zero.</summary>
    public int ExpertDeliverySeals { get; init; }

    /// <summary>ClassJob row of the crafter who can desynthesize this, or zero.</summary>
    public uint DesynthJobId { get; init; }

    /// <summary>Aetherial gear has a high number, but is as common as green gear.</summary>
    public int EffectiveRarity => this.Rarity == 7 ? 2 : this.Rarity;

    /// <summary>False for the few pieces of gear that never yield materia.</summary>
    public bool YieldsMateria { get; init; }

    public bool CanBeDesynthesized => this.IsGear && this.DesynthJobId > 0;

    public bool CanBeDelivered => this.IsGear && this.ExpertDeliverySeals > 0;

    /// <summary>
    /// True for crafted gear and for what dungeons, quests and the Grand Company hand out along the way. Raid and tomestone gear is rarer.
    /// Relics, job armor, event tools and gear from before the game's relaunch are worth nothing to vendors or cannot be desynthesized.
    /// </summary>
    public bool CanBeEarnedAgain =>
        this.IsGear && this.EquipLevel > 1 && this.VendorPrice > 0 && this.EffectiveRarity <= 2 && (!this.Untradable || this.DesynthJobId > 0);

    /// <summary>True when the job can wear it, sooner or later, and gets something out of it.</summary>
    public bool Suits(JobInfo job) =>
        (this.JobMask & job.Mask) != 0 && (this.Stats == MainStats.None || job.MainStat == MainStats.None || (this.Stats & job.MainStat) != 0);

    public bool IsGear => this.Slot is not null && this.Kind != ItemKind.SoulCrystal;
}

/// <summary>One occupied slot.</summary>
public sealed record ItemStack
{
    public required ItemDef Def { get; init; }

    public required BagArea Area { get; init; }

    /// <summary>Raw game container id.</summary>
    public required uint Container { get; init; }

    public required int Slot { get; init; }

    public required int Quantity { get; init; }

    public bool IsHq { get; init; }

    public bool IsCollectable { get; init; }

    public int MateriaCount { get; init; }

    /// <summary>0 to 10000, where 10000 is ready for extraction.</summary>
    public int Spiritbond { get; init; }

    /// <summary>0 to 30000.</summary>
    public int Condition { get; init; } = FullCondition;

    /// <summary>Glamoured, dyed or carrying a crest.</summary>
    public bool Personalized { get; init; }

    public IReadOnlyList<string> Gearsets { get; init; } = [];

    /// <summary>True for items that teach something the character does not know yet.</summary>
    public bool Unlearned { get; init; }

    public const int FullCondition = 30000;

    public const int FullSpiritbond = 10000;

    public uint RuleKey => ItemRules.Key(this.Def.Id, this.IsHq);

    /// <summary>High quality items sell to vendors for ten percent more.</summary>
    public long VendorUnitPrice => this.IsHq
        ? (this.Def.VendorPrice * 11L + 9) / 10
        : this.Def.VendorPrice;

    public bool CanSellToVendor => this.Def.VendorPrice > 0;

    /// <summary>Gear binds as soon as it has been worn, after which it can no longer be listed.</summary>
    public bool CanListOnMarket =>
        this.Def.Marketable
        && !this.IsCollectable
        && (!this.Def.IsGear || (this.Spiritbond == 0 && this.Condition >= FullCondition));

    public bool CanDeliver => this.Def.CanBeDelivered;

    public bool CanDesynth => this.Def.CanBeDesynthesized;

    public bool CanDiscard => !this.Def.Indisposable;

    /// <summary>Melded gear is left out. It stays with the player anyway, and nobody wants to see its materia at risk.</summary>
    public bool CanExtract => this.Def is { IsGear: true, YieldsMateria: true } && this.Spiritbond >= FullSpiritbond && this.MateriaCount == 0 && !this.IsCollectable;

    /// <summary>True when the other stack is still the same thing in the same place.</summary>
    public bool IsSameAs(ItemStack? other) =>
        other is not null
        && other.Container == this.Container
        && other.Slot == this.Slot
        && other.Def.Id == this.Def.Id
        && other.IsHq == this.IsHq
        && other.IsCollectable == this.IsCollectable;
}

public sealed record GearsetInfo(string Name, uint JobId, int ItemLevel, IReadOnlyDictionary<GearSlot, int> SlotItemLevels)
{
    /// <summary>The pieces themselves, as jobs without a gear set of their own may be able to wear them too.</summary>
    public IReadOnlyList<ItemDef> Items { get; init; } = [];
}

public static class ItemClassifier
{
    private static readonly HashSet<uint> TreasureIds =
    [
        5823, 5824, 5825, 5826, 5827, // Allagan pieces
        22500, 22501, 22502, 22503, 22504, 22505, 22506, 22507, // Salvaged accessories from voyages
    ];

    /// <summary>Maps the game's ItemUICategory rows to a family.</summary>
    public static ItemKind Classify(uint itemId, uint uiCategory) => uiCategory switch
    {
        _ when TreasureIds.Contains(itemId) => ItemKind.Treasure,
        >= 1 and <= 11 or 84 or 87 or 88 or 89 or 96 or 97 or 98 or (>= 105 and <= 111) or 113 => ItemKind.Weapon,
        (>= 12 and <= 32) or 99 => ItemKind.Tool,
        33 => ItemKind.FishingTackle,
        >= 34 and <= 38 => ItemKind.Armor,
        >= 40 and <= 43 => ItemKind.Accessory,
        44 => ItemKind.Medicine,
        45 or 47 => ItemKind.Ingredient,
        46 => ItemKind.Food,
        (>= 48 and <= 54) or 56 or 60 or 83 => ItemKind.Material,
        55 => ItemKind.Dye,
        57 or (>= 64 and <= 80) or 95 => ItemKind.Furnishing,
        58 => ItemKind.Materia,
        59 => ItemKind.Crystal,
        62 => ItemKind.SoulCrystal,
        81 => ItemKind.Minion,
        82 => ItemKind.Gardening,
        85 => ItemKind.Seasonal,
        86 => ItemKind.Card,
        (>= 90 and <= 93) or (>= 101 and <= 104) => ItemKind.VesselPart,
        94 => ItemKind.Orchestrion,
        100 => ItemKind.Currency,
        112 => ItemKind.Outfit,
        _ => ItemKind.Misc,
    };

    public static string Label(this ItemKind kind) => kind switch
    {
        ItemKind.Weapon => "Weapons",
        ItemKind.Tool => "Crafting & gathering tools",
        ItemKind.Armor => "Armor",
        ItemKind.Accessory => "Accessories",
        ItemKind.SoulCrystal => "Soul crystals",
        ItemKind.Food => "Food",
        ItemKind.Medicine => "Medicine",
        ItemKind.Materia => "Materia",
        ItemKind.Material => "Crafting materials",
        ItemKind.Ingredient => "Ingredients & seafood",
        ItemKind.Crystal => "Crystals",
        ItemKind.Dye => "Dyes",
        ItemKind.Furnishing => "Furnishings",
        ItemKind.Gardening => "Gardening",
        ItemKind.Minion => "Minions",
        ItemKind.Card => "Triple Triad cards",
        ItemKind.Orchestrion => "Orchestrion rolls",
        ItemKind.FishingTackle => "Fishing tackle",
        ItemKind.VesselPart => "Airship & submersible parts",
        ItemKind.Seasonal => "Seasonal items",
        ItemKind.Treasure => "Vendor treasure",
        ItemKind.Outfit => "Outfits",
        ItemKind.Currency => "Currency",
        _ => "Miscellany",
    };
}
