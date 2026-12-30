using static JunkAway.Core.Tests.TestData;

namespace JunkAway.Core.Tests;

public class SpareGearTests
{
    private readonly CleanupSettings settings = new();

    /// <summary>A Black Mage at level 80 whose set has fallen behind, and a Paladin who is done.</summary>
    private static readonly GearsetInfo[] Sets = [Gearset(25, 300, (GearSlot.Head, 300), (GearSlot.Ring, 300)), Gearset(19, 700, (GearSlot.Head, 700))];

    private static readonly Dictionary<uint, JobInfo> Levels = new(Jobs) { [25] = Jobs[25] with { Level = 80, MainStat = MainStats.Intelligence } };

    private static ItemStack Drop(uint id, int level, int itemLevel, GearSlot slot = GearSlot.Head, string job = "BLM") => Gear(id, $"Drop {id}", itemLevel, slot, job) with
    {
        Slot = (int)id,
        Area = BagArea.Armoury,
        Def = Gear(id, $"Drop {id}", itemLevel, slot, job).Def with
        {
            EquipLevel = level, Rarity = 2, Unique = true, Untradable = true, Marketable = false, DesynthJobId = 13, ExpertDeliverySeals = 500,
        },
    };

    private Verdict Judge(ItemStack stack, params ItemStack[] others) => this.JudgeWith(Sets, stack, others);

    private Verdict JudgeWith(GearsetInfo[] sets, ItemStack stack, params ItemStack[] others) => Advisor.Evaluate(
        stack, null, this.settings, new AdvisorContext(sets, Levels, Now) { CanDeliver = true, ReadGear = () => [stack, .. others] });

    [Fact]
    public void OnlyTheBestPieceForAJobStays()
    {
        ItemStack best = Drop(3, 80, 450), second = Drop(2, 78, 430), third = Drop(1, 75, 400);
        Assert.Equal("The best you have for your Black Mage", this.Judge(best, second, third).Reason);
        Assert.All(new[] { second, third }, s =>
        {
            var verdict = this.Judge(s, best, second, third);
            Assert.Equal(CleanupAction.Deliver, verdict.Action);
            Assert.Contains("something better", verdict.Spare);
            Assert.Contains(verdict.Spare, verdict.Tips);
        });

        // Once the best one is gone, the next one takes its place.
        Assert.Equal(CleanupAction.Keep, this.Judge(second, third).Action);
    }

    [Fact]
    public void TwoRingsStayAndOfTwinsExactlyOne()
    {
        var rings = Enumerable.Range(1, 4).Select(i => Drop((uint)i, 80, 400 + i, GearSlot.Ring)).ToArray();
        Assert.Equal([1u, 2u], rings.Where(r => this.Judge(r, rings).Action != CleanupAction.Keep).Select(r => r.Def.Id));

        var twins = new[] { Drop(1, 80, 400), Drop(1, 80, 400) with { Slot = 9 } };
        Assert.Single(twins, t => this.Judge(t, twins).Action == CleanupAction.Keep);
    }

    [Fact]
    public void GearForLowLevelsIsNotWorthASlot()
    {
        Dictionary<uint, JobInfo> low = new(Levels) { [25] = Levels[25] with { Level = 32 } };
        Verdict At(int level) => Advisor.Evaluate(
            Drop(1, level, level), null, this.settings, new AdvisorContext([Gearset(25, 10, (GearSlot.Head, 10))], low, Now) { CanDeliver = true, ReadGear = () => [Drop(1, level, level)] });
        Assert.Equal((CleanupAction.Deliver, "Spare gear: level 30 gear is quickly outgrown"), (At(30).Action, At(30).Spare));
        this.settings.SpareGearLevel = 20;
        Assert.Equal(CleanupAction.Keep, At(30).Action);
        Assert.Contains(At(35).Protections, p => p.Kind == ProtectionKind.Leveling);
    }

    [Fact]
    public void WhatVendorsSellCanBeBoughtAgain()
    {
        var gear = Drop(1, 80, 400);
        gear = gear with { Def = gear.Def with { Rarity = 1, SoldForGil = true } };
        Assert.Contains("vendors sell this", this.Judge(gear).Spare);
        Assert.Equal(CleanupAction.Keep, this.Judge(gear with { IsHq = true }).Action);
    }

    [Fact]
    public void WithoutAGearSetTheBestWearablePiecesStay()
    {
        this.settings.SpareGearLevel = 90;
        Assert.Contains("no gear set", this.JudgeWith([], Drop(1, 78, 400)).Reason);
        Assert.Equal(CleanupAction.Deliver, this.JudgeWith([], Drop(1, 78, 400), Drop(2, 80, 410)).Action);
        Assert.Equal(CleanupAction.Deliver, this.JudgeWith([], Drop(1, 82, 420)).Action);
        Assert.Equal(CleanupAction.Deliver, this.JudgeWith([], Drop(1, 60, 200)).Action);

        // What is being worn counts as well.
        Assert.Equal(CleanupAction.Deliver, this.JudgeWith([], Drop(1, 78, 400), Drop(2, 80, 410) with { Area = BagArea.Equipped }).Action);
    }

    [Fact]
    public void EveryJobGetsAsked()
    {
        // The Paladin has a gear set and outgrows this soon, but the Warrior has nothing else.
        Dictionary<uint, JobInfo> low = new(Levels) { [19] = Levels[19] with { Level = 30 }, [21] = Levels[21] with { Level = 30 } };
        var helm = Drop(1, 30, 30) with { Def = Drop(1, 30, 30).Def with { JobMask = MaskOf("PLD", "WAR") } };
        var verdict = Advisor.Evaluate(
            helm, null, this.settings, new AdvisorContext([Gearset(19, 10, (GearSlot.Head, 10))], low, Now) { CanDeliver = true, ReadGear = () => [helm] });
        Assert.Contains("Warrior has no gear set", verdict.Reason);
    }

    [Fact]
    public void OnlyWhatFitsTheJobCounts()
    {
        ItemStack For(uint id, int itemLevel, MainStats stats) => Drop(id, 80, itemLevel) with { Def = Drop(id, 80, itemLevel).Def with { Stats = stats } };
        ItemStack robe = For(1, 400, MainStats.Intelligence), armor = For(2, 450, MainStats.Strength);
        Assert.Equal(CleanupAction.Keep, this.Judge(robe, armor).Action);
        Assert.Equal(CleanupAction.Deliver, this.Judge(armor, robe).Action);
    }

    [Fact]
    public void NobodyCountsOnGearThatIsAboutToGo()
    {
        ItemStack best = Drop(2, 80, 450), second = Drop(1, 78, 430);
        this.settings.Rules.Set(2, false, RuleAction.Vendor);
        Assert.Equal(CleanupAction.Keep, this.Judge(second, best).Action);
        this.settings.Rules.Set(2, false, RuleAction.Lock);
        Assert.Equal(CleanupAction.Deliver, this.Judge(second, best).Action);
    }

    [Fact]
    public void RulesOfYourOwnAreNotSpareGearAndGroupsLeaveTheBest()
    {
        ItemStack best = Drop(2, 80, 450), second = Drop(1, 78, 430);
        this.settings.Rules.Groups.Add(new GroupRule { Action = RuleAction.Deliver, OnlyGear = true });
        Assert.Equal(CleanupAction.Keep, this.Judge(best, second).Action);
        Assert.Equal(CleanupAction.Deliver, this.Judge(second, best).Action);
        Assert.NotNull(this.Judge(second, best).Spare);

        this.settings.Rules.Set(1, false, RuleAction.Vendor);
        Assert.Equal((CleanupAction.Vendor, null), (this.Judge(second, best).Action, this.Judge(second, best).Spare));
    }

    [Fact]
    public void WhatCannotBeEarnedAgainStaysProtected()
    {
        var spare = Drop(1, 60, 200);
        ItemStack With(Func<ItemDef, ItemDef> change) => spare with { Def = change(spare.Def) };
        Assert.Equal(CleanupAction.Deliver, this.Judge(spare).Action);
        Assert.Equal(CleanupAction.Keep, this.Judge(With(d => d with { VendorPrice = 0 })).Action);
        Assert.Equal(CleanupAction.Keep, this.Judge(With(d => d with { DesynthJobId = 0 })).Action);
        Assert.Equal(CleanupAction.Keep, this.Judge(With(d => d with { EquipLevel = 1 })).Action);
        Assert.Equal(CleanupAction.Keep, this.Judge(With(d => d with { EquipLevel = 100 })).Action);
        Assert.Equal(CleanupAction.Keep, this.Judge(spare with { Gearsets = ["Old set"] }).Action);
        Assert.Equal(CleanupAction.Keep, this.Judge(spare with { MateriaCount = 1 }).Action);
        Assert.Equal(CleanupAction.Keep, this.Judge(spare with { Personalized = true }).Action);
    }

    [Fact]
    public void BlueGearFromEarlierExpansionsIsUpToThePlayer()
    {
        ItemStack Blue(int level) => Drop(1, level, 200) with { Def = Drop(1, level, 200).Def with { Rarity = 3 } };
        Assert.Equal((CleanupAction.Keep, true), (this.Judge(Blue(60)).Action, this.Judge(Blue(60)).IsPastEndgame));
        Assert.False(this.Judge(Blue(60) with { MateriaCount = 1 }).IsPastEndgame);
        Assert.False(this.Judge(Blue(100)).IsPastEndgame);
        this.settings.ReleaseOutgrownGear = true;
        Assert.Equal(CleanupAction.Deliver, this.Judge(Blue(60)).Action);

        // Better than what a job wears, now or much later: only the best piece stays.
        ItemStack Better(uint id, int level, int itemLevel) => Drop(id, level, itemLevel) with { Def = Blue(level).Def with { Id = id, ItemLevel = itemLevel } };
        ItemStack best = Better(3, 90, 600), second = Better(2, 80, 500);
        Assert.Equal(CleanupAction.Keep, this.Judge(best, second).Action);
        Assert.Equal(CleanupAction.Keep, this.Judge(second, best).Action); // Can be worn now, the other one can't.
        Assert.Equal(CleanupAction.Deliver, this.Judge(Better(1, 80, 490), best, second).Action);
        Assert.NotNull(this.Judge(Better(1, 80, 490), best, second).Spare);
    }

    [Fact]
    public void WhatIsStoredOrNeededElsewhereStays()
    {
        var spare = Drop(1, 60, 200);
        Assert.Equal(CleanupAction.Keep, this.Judge(spare with { Area = BagArea.Storage }).Action);
        var context = new AdvisorContext(Sets, Levels, Now) { CanDeliver = true };
        Assert.Equal(CleanupAction.Deliver, Advisor.Evaluate(spare, null, this.settings, context).Action);
        Assert.Equal(CleanupAction.Keep, Advisor.Evaluate(spare, null, this.settings, context with { WantedItems = new HashSet<uint> { 1 } }).Action);
        Assert.Equal(CleanupAction.Keep, Advisor.Evaluate(spare, null, this.settings, context with { QuestItems = new HashSet<uint> { 1 } }).Action);
    }

    [Fact]
    public void TheOnlyWeaponOfAJobWithoutAGearSetStays()
    {
        ItemStack staff = Drop(1, 30, 30, GearSlot.MainHand), better = Drop(2, 35, 35, GearSlot.MainHand);
        Assert.Equal(CleanupAction.Keep, this.JudgeWith([], staff).Action);
        Assert.Equal(CleanupAction.Deliver, this.JudgeWith([], staff, better).Action);
    }

    [Fact]
    public void CanBeSwitchedOffAndOnlySpeaksUpWhenItMakesADifference()
    {
        Assert.Null(this.Judge(Gear() with { Def = Gear().Def with { Marketable = false } }).Spare);
        this.settings.ReleaseSpareGear = false;
        Assert.Equal(CleanupAction.Keep, this.Judge(Drop(1, 75, 400), Drop(2, 80, 450)).Action);
    }
}
