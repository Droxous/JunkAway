using Xunit;
using static JunkAway.Core.Tests.TestData;

namespace JunkAway.Core.Tests;

public class GearUseTests
{
    private static readonly Dictionary<uint, JobInfo> AllJobs = Jobs.Values
        .Select(j => j.Id == 19 ? j with { BaseClass = 1 } : j)
        .Append(new JobInfo(1, "GLA", "Gladiator", JobRole.Tank, 2, 100) { BaseClass = 1 })
        .Append(new JobInfo(32, "DRK", "Dark Knight", JobRole.Tank, 5, 0))
        .ToDictionary(j => j.Id);

    private static readonly GearsetInfo Paladin = Gearset(19, 700, (GearSlot.MainHand, 700), (GearSlot.Head, 700), (GearSlot.Ring, 700)) with
    {
        Items = [Gear(1, itemLevel: 700).Def, Gear(2, itemLevel: 700, slot: GearSlot.Ring).Def, Gear(3, itemLevel: 700, slot: GearSlot.Ring).Def],
    };

    private static AdvisorContext With(params GearsetInfo[] gearsets) => new(gearsets, AllJobs, Now);

    /// <summary>What dungeons drop: blue, unique, untradable.</summary>
    private static ItemStack Drop(int itemLevel, GearSlot slot = GearSlot.Head, int equipLevel = 90, int rarity = 3, params string[] jobs)
    {
        var gear = Gear(500, "Drop", itemLevel, slot, jobs);
        return gear with
        {
            Area = BagArea.Armoury,
            Def = gear.Def with { Rarity = rarity, Unique = true, Untradable = true, Marketable = false, EquipLevel = equipLevel },
        };
    }

    private static Verdict Judge(ItemStack stack, AdvisorContext context, bool release = true) =>
        Advisor.Evaluate(stack, null, new CleanupSettings { ReleaseOutgrownGear = release }, context);

    [Fact]
    public void Outgrown_gear_is_sold_from_the_armoury_chest()
    {
        // The warrior has no gear set, but can wear the paladin's helmet.
        var verdict = Judge(Drop(690), With(Paladin));
        Assert.Equal(CleanupAction.Vendor, verdict.Action);
        Assert.Empty(verdict.Protections);
        Assert.Contains(verdict.Tips, t => t.Contains("at least as good"));
    }

    [Fact]
    public void It_stays_while_the_setting_is_off() => Assert.Equal(CleanupAction.Keep, Judge(Drop(690), With(Paladin), release: false).Action);

    [Fact]
    public void Upgrades_stay() => Assert.Contains(Judge(Drop(710), With(Paladin)).Protections, p => p.Kind == ProtectionKind.Upgrade);

    [Fact]
    public void Gear_set_items_stay() =>
        Assert.Contains(Judge(Drop(600) with { Gearsets = ["Old"] }, With(Paladin)).Protections, p => p.Kind == ProtectionKind.Gearset);

    [Fact]
    public void Gear_for_a_job_without_anything_comparable_stays() =>
        Assert.Equal(CleanupAction.Keep, Judge(Drop(400, equipLevel: 80, jobs: "WHM"), With(Paladin)).Action);

    [Fact]
    public void Better_gear_for_much_later_stays()
    {
        var mage = Gearset(25, 120, (GearSlot.Head, 120));
        Assert.Equal(CleanupAction.Keep, Judge(Drop(560, equipLevel: 80, jobs: "BLM"), With(Paladin, mage)).Action);
        Assert.Equal(CleanupAction.Vendor, Judge(Drop(110, equipLevel: 50, jobs: "BLM"), With(Paladin, mage)).Action);
    }

    [Fact]
    public void Only_the_best_gear_set_of_a_job_counts()
    {
        var glamour = Gearset(19, 10, (GearSlot.Head, 10));
        Assert.Equal(CleanupAction.Vendor, Judge(Drop(690), With(glamour, Paladin)).Action);
    }

    [Fact]
    public void Rare_beginner_and_cherished_gear_stays()
    {
        Assert.Equal(CleanupAction.Keep, Judge(Drop(100, rarity: 4), With(Paladin)).Action);
        Assert.Equal(CleanupAction.Keep, Judge(Drop(1, equipLevel: 1), With(Paladin)).Action);
        Assert.Equal(CleanupAction.Keep, Judge(Drop(100) with { MateriaCount = 1 }, With(Paladin)).Action);
        Assert.Equal(CleanupAction.Keep, Judge(Drop(100) with { Personalized = true }, With(Paladin)).Action);
        Assert.Equal(CleanupAction.Keep, Judge(Drop(100) with { Spiritbond = ItemStack.FullSpiritbond }, With(Paladin)).Action);
    }

    [Fact]
    public void Classes_and_locked_jobs_do_not_hold_gear_back()
    {
        var sword = Gear(500, itemLevel: 690, slot: GearSlot.MainHand).Def with { JobMask = AllJobs[1].Mask | AllJobs[19].Mask | AllJobs[32].Mask };
        Assert.True(GearUse.IsOutgrown(sword, With(Paladin)));
    }

    [Fact]
    public void Nothing_is_outgrown_while_gear_sets_or_levels_are_unknown()
    {
        var def = Drop(100).Def;
        Assert.False(GearUse.IsOutgrown(def, With()));
        var unknown = AllJobs.Values.Select(j => j with { Level = 0 }).ToDictionary(j => j.Id);
        Assert.False(GearUse.IsOutgrown(def, new AdvisorContext([Paladin], unknown, Now)));
    }

    [Fact]
    public void One_ring_leaves_room_for_another()
    {
        var ring = Drop(690, GearSlot.Ring, jobs: "PLD").Def;
        Assert.True(GearUse.IsOutgrown(ring, With(Paladin)));
        Assert.False(GearUse.IsOutgrown(ring, With(Paladin with { Items = [.. Paladin.Items.Take(2)] })));
    }

    [Fact]
    public void What_a_miner_wears_does_nothing_in_a_fight()
    {
        var everyone = Drop(690, GearSlot.Ears, 90, 3, "PLD", "WAR", "MIN").Def;
        var miner = Gearset(16, 700, (GearSlot.Ears, 700)) with { Items = [everyone with { Id = 4, ItemLevel = 700 }] };
        Assert.False(GearUse.IsOutgrown(everyone, With(miner)));
        var fighter = Gearset(19, 700, (GearSlot.Ears, 700)) with { Items = miner.Items };
        Assert.True(GearUse.IsOutgrown(everyone with { JobMask = AllJobs[19].Mask | AllJobs[21].Mask }, With(miner, fighter)));
    }

    [Fact]
    public void Stored_gear_is_left_where_it_is() =>
        Assert.Equal(CleanupAction.Keep, Judge(Drop(690) with { Area = BagArea.Storage }, With(Paladin)).Action);

    [Fact]
    public void Locks_still_win()
    {
        var settings = new CleanupSettings { ReleaseOutgrownGear = true };
        settings.Rules.Set(500, false, RuleAction.Lock);
        Assert.Equal(CleanupAction.Keep, Advisor.Evaluate(Drop(690), null, settings, With(Paladin)).Action);
    }
}
