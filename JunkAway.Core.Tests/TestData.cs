using JunkAway.Core;

namespace JunkAway.Core.Tests;

internal static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public static readonly Dictionary<uint, JobInfo> Jobs = new JobInfo[]
    {
        new(19, "PLD", "Paladin", JobRole.Tank, 1, 100),
        new(21, "WAR", "Warrior", JobRole.Tank, 3, 100),
        new(24, "WHM", "White Mage", JobRole.Healer, 11, 90),
        new(25, "BLM", "Black Mage", JobRole.Caster, 41, 50),
        new(16, "MIN", "Miner", JobRole.Gatherer, 201, 100),
    }.ToDictionary(j => j.Id);

    public static ulong MaskOf(params string[] jobs) => Jobs.Values.Where(j => jobs.Contains(j.Abbreviation)).Aggregate(0UL, (m, j) => m | j.Mask);

    public static AdvisorContext Context(params GearsetInfo[] gearsets) => new(gearsets, Jobs, Now);

    public static GearsetInfo Gearset(uint jobId, int itemLevel, params (GearSlot Slot, int Level)[] slots) =>
        new($"Set {jobId}", jobId, itemLevel, slots.ToDictionary(s => s.Slot, s => s.Level));

    public static ItemStack Gear(uint id = 100, string name = "Old Helm", int itemLevel = 100, GearSlot slot = GearSlot.Head, params string[] jobs) => new()
    {
        Def = new ItemDef
        {
            Id = id,
            Name = name,
            Kind = ItemKind.Armor,
            ItemLevel = itemLevel,
            EquipLevel = 50,
            Slot = slot,
            JobMask = MaskOf(jobs.Length == 0 ? ["PLD", "WAR"] : jobs),
            VendorPrice = 200,
            Marketable = true,
        },
        Area = BagArea.Inventory,
        Container = 0,
        Slot = 0,
        Quantity = 1,
    };

    public static ItemStack Item(uint id = 200, string name = "Thing", ItemKind kind = ItemKind.Misc, int quantity = 1, uint vendor = 1, int slot = 0, bool hq = false, int stackSize = 999) => new()
    {
        Def = new ItemDef { Id = id, Name = name, Kind = kind, VendorPrice = vendor, StackSize = stackSize, Marketable = true, UiCategoryOrder = (int)kind },
        Area = BagArea.Inventory,
        Container = (uint)(slot / 35),
        Slot = slot % 35,
        Quantity = quantity,
        IsHq = hq,
    };

    public static MarketQuote Quote(double? min = null, double? average = null, double sales = 5, double? hqMin = null, double? hqAverage = null, double ageHours = 1) => new(
        0,
        new QualityQuote(min, average, null, sales, null),
        new QualityQuote(hqMin, hqAverage, null, sales, null),
        Now.AddHours(-ageHours));
}
