using System.Reflection;
using Dalamud.Game;
using JunkAway.Core;
using Lumina.Excel.Sheets;

namespace JunkAway.Game;

/// <summary>Turns the game's item sheets into <see cref="ItemDef"/> records.</summary>
internal sealed class ItemCatalog
{
    /// <summary>Lower ids are gil, crystals and similar, which special shops reference for other reasons.</summary>
    private const uint FirstRegularItem = 100;

    private readonly Dictionary<uint, ItemDef?> definitions = [];
    private readonly Dictionary<uint, ulong> jobMasks = [];
    private readonly List<(PropertyInfo Property, uint JobId)> jobColumns = [];
    private readonly HashSet<uint> armoireItems;
    private readonly HashSet<uint> exchangeItems;
    private readonly HashSet<uint> soldForGil;

    public ItemCatalog()
    {
        this.armoireItems = Svc.Data.GetExcelSheet<Cabinet>()
            .Select(c => c.Item.RowId)
            .Where(id => id != 0)
            .ToHashSet();
        this.exchangeItems = Svc.Data.GetExcelSheet<SpecialShop>()
            .SelectMany(shop => shop.Item)
            .SelectMany(entry => entry.ItemCosts)
            .Where(cost => cost.CurrencyCost > 0 && cost.ItemCost.RowId >= FirstRegularItem)
            .Select(cost => cost.ItemCost.RowId)
            .ToHashSet();

        this.soldForGil = Svc.Data.GetSubrowExcelSheet<GilShopItem>().SelectMany(shop => shop).Select(entry => entry.Item.RowId).ToHashSet();
        this.LevelCap = Svc.Data.GetExcelSheet<Item>().Max(i => (int)i.LevelEquip);

        // ClassJobCategory has one flag per job, in ClassJob order. New jobs show up as unnamed columns
        // until Lumina catches up, in which case the position still identifies them.
        var byAbbreviation = Svc.Data.GetExcelSheet<ClassJob>(ClientLanguage.English)
            .Where(j => !j.Abbreviation.IsEmpty)
            .ToDictionary(j => j.Abbreviation.ExtractText(), j => j.RowId);
        var flags = typeof(ClassJobCategory).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(bool));
        foreach (var (position, property) in flags.Index())
            this.jobColumns.Add((property, byAbbreviation.GetValueOrDefault(property.Name, (uint)position)));
    }

    /// <summary>The highest level that any gear asks for.</summary>
    public int LevelCap { get; }

    public ItemDef? Get(uint itemId)
    {
        if (!this.definitions.TryGetValue(itemId, out var def))
            this.definitions[itemId] = def = this.Create(itemId);
        return def;
    }

    /// <summary>All playable jobs with the character's current levels.</summary>
    public static Dictionary<uint, JobInfo> ReadJobs()
    {
        var sheet = Svc.Data.GetExcelSheet<ClassJob>();
        var baseClasses = sheet.Where(j => j.ClassJobParent.RowId != j.RowId).Select(j => j.ClassJobParent.RowId).ToHashSet();
        return sheet.Where(j => j.RowId is > 0 and < 64 && j.UIPriority > 0)
            .Select(j => new JobInfo(
                j.RowId,
                j.Abbreviation.ExtractText(),
                j.Name.ExtractText(),
                JobInfo.RoleFromPriority(j.UIPriority),
                j.UIPriority,
                Svc.PlayerState.IsLoaded ? Svc.PlayerState.GetClassJobLevel(j) : 0)
                {
                    MainStat = MainStatOf(j),
                    IsBaseClass = baseClasses.Contains(j.RowId),
                })
            .ToDictionary(j => j.Id);
    }

    private static MainStats MainStatOf(ClassJob job) => JobInfo.RoleFromPriority(job.UIPriority) switch
    {
        JobRole.Crafter => MainStats.Crafting,
        JobRole.Gatherer => MainStats.Gathering,
        _ => StatOf(job.PrimaryStat),
    };

    /// <summary>By row of the BaseParam sheet.</summary>
    private static MainStats StatOf(uint param) => param switch
    {
        1 => MainStats.Strength,
        2 => MainStats.Dexterity,
        4 => MainStats.Intelligence,
        5 => MainStats.Mind,
        10 or 72 or 73 => MainStats.Gathering,
        11 or 70 or 71 => MainStats.Crafting,
        _ => MainStats.None,
    };

    private ItemDef? Create(uint itemId)
    {
        if (Svc.Data.GetExcelSheet<Item>().GetRowOrDefault(itemId) is not { } row || row.Name.IsEmpty)
            return null;

        var slot = SlotOf(row.EquipSlotCategory.ValueNullable);
        var itemLevel = (int)row.LevelItem.RowId;
        var category = row.ItemUICategory.ValueNullable;
        var seals = slot is not null && slot != GearSlot.SoulCrystal && row.Rarity is 2 or 3 or 7
            ? Svc.Data.GetExcelSheet<GCSupplyDutyReward>().GetRowOrDefault((uint)itemLevel)?.SealsExpertDelivery ?? 0
            : 0;

        return new ItemDef
        {
            Id = itemId,
            Name = row.Name.ExtractText(),
            IconId = row.Icon,
            Kind = ItemClassifier.Classify(itemId, row.ItemUICategory.RowId),
            UiCategory = row.ItemUICategory.RowId,
            UiCategoryName = category?.Name.ExtractText() ?? string.Empty,
            UiCategoryOrder = category is { } c ? (c.OrderMajor * 1000) + c.OrderMinor : int.MaxValue,
            Rarity = row.Rarity,
            ItemLevel = itemLevel,
            EquipLevel = row.LevelEquip,
            Slot = slot,
            JobMask = slot is null ? 0 : this.JobMaskOf(row.ClassJobCategory.RowId),
            Stats = slot is null ? MainStats.None : row.BaseParam.Aggregate(MainStats.None, (stats, param) => stats | StatOf(param.RowId)),
            SoldForGil = this.soldForGil.Contains(itemId),
            VendorPrice = row.PriceLow,
            StackSize = (int)row.StackSize,
            Marketable = row.ItemSearchCategory.RowId != 0 && !row.IsUntradable,
            Untradable = row.IsUntradable,
            Unique = row.IsUnique,
            Indisposable = row.IsIndisposable,
            ArmoireStorable = this.armoireItems.Contains(itemId),
            ExchangeCurrency = slot is null && this.exchangeItems.Contains(itemId),
            ExpertDeliverySeals = (int)seals,
            YieldsMateria = row.MaterializeType > 0,
            DesynthJobId = row.Desynth > 0 ? row.ClassJobRepair.RowId : 0,
        };
    }

    private ulong JobMaskOf(uint categoryId)
    {
        if (this.jobMasks.TryGetValue(categoryId, out var mask))
            return mask;

        if (Svc.Data.GetExcelSheet<ClassJobCategory>().GetRowOrDefault(categoryId) is { } category)
        {
            object boxed = category;
            foreach (var (property, jobId) in this.jobColumns)
            {
                if (jobId < 64 && property.GetValue(boxed) is true)
                    mask |= 1UL << (int)jobId;
            }
        }

        return this.jobMasks[categoryId] = mask;
    }

    private static GearSlot? SlotOf(EquipSlotCategory? category) => category switch
    {
        null => null,
        { MainHand: 1 } => GearSlot.MainHand,
        { OffHand: 1 } => GearSlot.OffHand,
        { Body: 1 } => GearSlot.Body,
        { Head: 1 } => GearSlot.Head,
        { Legs: 1 } => GearSlot.Legs,
        { Gloves: 1 } => GearSlot.Hands,
        { Feet: 1 } => GearSlot.Feet,
        { Waist: 1 } => GearSlot.Waist,
        { Ears: 1 } => GearSlot.Ears,
        { Neck: 1 } => GearSlot.Neck,
        { Wrists: 1 } => GearSlot.Wrists,
        { FingerL: 1 } or { FingerR: 1 } => GearSlot.Ring,
        { SoulCrystal: 1 } => GearSlot.SoulCrystal,
        _ => null,
    };
}
