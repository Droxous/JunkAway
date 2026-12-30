using static JunkAway.Core.Tests.TestData;

namespace JunkAway.Core.Tests;

public class GroupRuleTests
{
    private readonly CleanupSettings settings = new() { KeepItemLevelMargin = 0 };

    private static ItemStack Green(int itemLevel = 100, bool marketable = false)
    {
        var gear = Gear(itemLevel: itemLevel);
        return gear with { Def = gear.Def with { Rarity = 2, Marketable = marketable, ExpertDeliverySeals = 300 } };
    }

    private Verdict Evaluate(ItemStack stack, MarketQuote? quote = null, params GearsetInfo[] gearsets) =>
        Advisor.Evaluate(stack, quote, this.settings, Context(gearsets) with { CanDeliver = true });

    [Fact]
    public void AllConditionsHaveToMatch()
    {
        var rule = new GroupRule { Action = RuleAction.Deliver, OnlyGear = true, Rarity = 2, MaxItemLevel = 600 };
        Assert.True(rule.Matches(Green(600)));
        Assert.False(rule.Matches(Green(601)));
        Assert.False(rule.Matches(Gear()));
        Assert.False(rule.Matches(Item()));
        Assert.True(new GroupRule { Name = " MAP " }.Matches(Item(name: "Timeworn Map")));
        Assert.False(new GroupRule { Name = "map", Hq = true }.Matches(Item(name: "Timeworn Map")));
        Assert.False(new GroupRule { Name = "map", Enabled = false }.Matches(Item(name: "Timeworn Map")));
        Assert.False(new GroupRule { Kind = ItemKind.Food }.Matches(Item(name: "Timeworn Map")));
    }

    [Fact]
    public void RulesWithoutConditionsDoNothing()
    {
        this.settings.Rules.Groups.Add(new GroupRule { Action = RuleAction.Discard, Name = "  " });
        Assert.Null(this.Evaluate(Green()).Group);
    }

    [Fact]
    public void TheItemsOwnRuleComesFirstThenTheFirstMatch()
    {
        this.settings.Rules.Groups.Add(new GroupRule { Action = RuleAction.Deliver, OnlyGear = true });
        this.settings.Rules.Groups.Add(new GroupRule { Action = RuleAction.Lock, OnlyGear = true });
        Assert.Equal(CleanupAction.Deliver, this.Evaluate(Green()).Action);
        this.settings.Rules.Set(100, false, RuleAction.Vendor);
        var verdict = this.Evaluate(Green());
        Assert.Equal(CleanupAction.Vendor, verdict.Action);
        Assert.Null(verdict.Group);
    }

    [Fact]
    public void GroupLocksAreAsFirmAsOthers()
    {
        this.settings.Rules.Groups.Add(new GroupRule { Action = RuleAction.Lock, Name = "map" });
        var map = Item(name: "Timeworn Map", quantity: 5);
        Assert.True(this.Evaluate(map, Quote(min: 90_000, average: 90_000)).IsHardProtected);
        Assert.True(this.settings.Rules.IsLocked(map));
        Assert.Null(StoragePlanner.Next([map], [map with { Container = 9 }], this.settings.Rules, _ => true, true));
    }

    /// <summary>Nobody has every item in mind that a group covers.</summary>
    [Theory]
    [InlineData(RuleAction.Vendor)]
    [InlineData(RuleAction.Deliver)]
    [InlineData(RuleAction.Discard)]
    public void GroupsNeverGiveAwaySomethingValuable(RuleAction action)
    {
        this.settings.Rules.Groups.Add(new GroupRule { Action = action, OnlyGear = true });
        var stack = Green(marketable: true);
        Assert.Contains("Worth about", this.Evaluate(stack, Quote(min: 90_000, average: 90_000)).Reason);
        Assert.Contains("not checked", this.Evaluate(stack).Reason);
        Assert.Contains("No price", this.Evaluate(stack, MarketQuote.Unknown(100)).Reason);
        Assert.NotEqual(CleanupAction.Keep, this.Evaluate(stack, Quote(min: 300, average: 300)).Action);
    }

    [Fact]
    public void ProtectionsStayExceptThoseTheRuleSpeaksAbout()
    {
        this.settings.KeepItemLevelMargin = 50;
        this.settings.KeepRarity = 2;
        var set = Gearset(24, 120, (GearSlot.Head, 120));
        var rule = new GroupRule { Action = RuleAction.Deliver, OnlyGear = true };
        this.settings.Rules.Groups.Add(rule);
        Assert.Equal(CleanupAction.Keep, this.Evaluate(Green(), null, set).Action);
        (rule.Rarity, rule.MaxItemLevel) = (2, 600);
        Assert.Equal(CleanupAction.Deliver, this.Evaluate(Green(), null, set).Action);
        Assert.Equal(CleanupAction.Keep, this.Evaluate(Green() with { MateriaCount = 1 }, null, set).Action);
        Assert.Equal(CleanupAction.Keep, this.Evaluate(Green() with { Gearsets = ["Tank"] }, null, set).Action);
    }

    [Fact]
    public void MarketGroupsStillWantTheSmallestPayout()
    {
        this.settings.Rules.Groups.Add(new GroupRule { Action = RuleAction.Market, OnlyGear = true });
        Assert.Equal(CleanupAction.Keep, this.Evaluate(Gear(), Quote(min: 500, average: 500)).Action);
        var verdict = this.Evaluate(Gear(), Quote(min: 5000, average: 5000, sales: 0));
        Assert.Equal(CleanupAction.Market, verdict.Action);
        Assert.Single(MarketPlanner.Plan([verdict], this.settings.Market));
    }

    [Fact]
    public void SharingKeepsGroupsAndLeavesOutNonsense()
    {
        var mine = new ItemRules();
        mine.Groups.Add(new GroupRule { Action = RuleAction.Deliver, OnlyGear = true, Rarity = 2, MaxItemLevel = 600 });
        mine.Groups.Add(new GroupRule { Action = RuleAction.Discard });
        mine.Groups.Add(new GroupRule { Action = (RuleAction)77, OnlyGear = true });
        mine.Groups.Add(new GroupRule { Action = RuleAction.Lock, Name = new string('x', 900) });
        var theirs = RuleShare.Import(RuleShare.Export(mine), _ => true)!;
        Assert.Equal(2, theirs.Groups.Count);
        Assert.True(theirs.Groups[0].IsSameAs(mine.Groups[0]));
        Assert.Equal(64, theirs.Groups[1].Name.Length);

        var other = new ItemRules { Groups = [new GroupRule { Action = RuleAction.Deliver, OnlyGear = true, Rarity = 2, MaxItemLevel = 600, Enabled = false }] };
        RuleShare.Merge(other, theirs);
        Assert.Equal(2, other.Groups.Count);
        Assert.False(other.Groups[0].Enabled);
    }
}

public class LevelingGearTests
{
    private static ItemStack For(int level, int itemLevel = 100)
    {
        var gear = Gear(itemLevel: itemLevel, jobs: "BLM");
        return gear with { Def = gear.Def with { EquipLevel = level, Marketable = false } };
    }

    private static bool Protects(ItemStack stack, CleanupSettings? settings = null, params GearsetInfo[] sets) =>
        Advisor.Evaluate(stack, null, settings ?? new CleanupSettings { KeepItemLevelMargin = 0 }, Context(sets)).Protections.Any(p => p.Kind == ProtectionKind.Leveling);

    [Fact]
    public void KeepsWhatALowerJobCanWearSoon()
    {
        var set = Gearset(25, 50, (GearSlot.Head, 50));
        Assert.True(Protects(For(55), null, set));
        Assert.False(Protects(For(56), null, set));
        Assert.False(Protects(For(50), null, set));
        Assert.False(Protects(For(55, itemLevel: 50), null, set));
        Assert.False(Protects(For(55)));
        Assert.False(Protects(For(55), new CleanupSettings { KeepItemLevelMargin = 0, LevelingRange = 0 }, set));
    }
}

public class DesynthYieldTests
{
    private static ItemDef Source(uint id = 1, int itemLevel = 500) => new() { Id = id, Name = "Gear", ItemLevel = itemLevel, DesynthJobId = 13, Slot = GearSlot.Head };

    [Fact]
    public void LearnsFromOwnResults()
    {
        var yields = new DesynthYields();
        double? Estimate(uint id = 1, int level = 500) => yields.Estimate(Source(id, level), item => item == 5 ? 100 : 10);
        yields.Record(Source(), [(5, 2)]);
        yields.Record(Source(), []);
        Assert.Null(Estimate());
        yields.Record(Source(), [(ItemRules.Key(5, true), 1), (6, 3), (0, 9)]);
        Assert.Equal(110, Estimate());
        Assert.Null(Estimate(2));
        for (var i = 0; i < 3; i++)
            yields.Record(Source(3), [(6, 1)]);
        Assert.Equal(60, Estimate(2));
        Assert.Null(Estimate(2, 510));
        Assert.Null(yields.Estimate(Source(), _ => null));
        Assert.Equal([5u, 6u], yields.Materials.Order());
    }

    private static Verdict Evaluate(double? worth, Action<CleanupSettings>? change = null)
    {
        var gear = Gear();
        var settings = new CleanupSettings();
        settings.PolicyFor(ItemKind.Armor).Desynth = true;
        change?.Invoke(settings);
        return Advisor.Evaluate(
            gear with { Def = gear.Def with { Marketable = false, DesynthJobId = 13 } }, null, settings,
            Context() with { DesynthSkills = new Dictionary<uint, float> { [13] = 1 }, DesynthValue = _ => worth });
    }

    [Fact]
    public void GoesWhereItBringsMost()
    {
        Assert.Equal(CleanupAction.Desynth, Evaluate(null).Action);
        Assert.Equal(CleanupAction.Desynth, Evaluate(900).Action);
        Assert.Equal(CleanupAction.Vendor, Evaluate(50).Action);
        Assert.Equal(CleanupAction.Desynth, Evaluate(50, s => s.DesynthOnlyForSkill = true).Action);
        Assert.Equal(CleanupAction.Desynth, Evaluate(50, s => s.DesynthWhenWorthIt = false).Action);
    }

    [Fact]
    public void MaterialsCountAtWhatTheyReallySellFor()
    {
        var market = new MarketSettings();
        var def = Item(vendor: 3).Def;
        Assert.Null(PriceAdvisor.MaterialValue(def, null, market));
        Assert.Equal(95, PriceAdvisor.MaterialValue(def, Quote(min: 9000, average: 100), market));
        Assert.Equal(3, PriceAdvisor.MaterialValue(def, Quote(min: 9000, average: 100, sales: 0), market));
        Assert.Equal(3, PriceAdvisor.MaterialValue(def with { Marketable = false }, null, market));
    }
}

public class SalesLedgerTests
{
    private static readonly DateTime Day = new(2026, 1, 1);
    private readonly SalesLedger ledger = new();

    private bool Look(int day, bool stillOpen, params ListedItem[] items) => this.ledger.Observe(1, "Anna", 34, items, Day.AddDays(day), stillOpen);

    private static ListedItem Potion(int price = 100, int quantity = 5) => new(7, false, quantity, price);

    [Fact]
    public void WhatIsGoneOnTheNextVisitHasBeenSold()
    {
        this.Look(0, false, Potion(), Potion(), Potion(200));
        Assert.Empty(this.ledger.Sales);
        this.Look(3, false, Potion());
        Assert.Equal([100, 200], this.ledger.Sales.Select(s => s.UnitPrice).Order());
        Assert.All(this.ledger.Sales, s => Assert.Equal((Day, Day.AddDays(3), "Anna"), (s.From, s.Until, s.Retainer)));
        Assert.Equal(Day, Assert.Single(this.ledger.Retainers[1].Items).Since);
        Assert.Equal(19, this.ledger.FreeSlots(34, []));
        Assert.Equal(19, this.ledger.FreeSlots(34, [1]));
        Assert.Null(this.ledger.FreeSlots(34, [1, 2]));
        Assert.Null(this.ledger.FreeSlots(35, []));
    }

    [Fact]
    public void DismissedRetainersNoLongerCount()
    {
        this.Look(0, false, Potion());
        this.ledger.Observe(2, "Bert", 34, [], Day, false);
        Assert.Equal(39, this.ledger.FreeSlots(34, [1, 2]));
        Assert.Equal(20, this.ledger.FreeSlots(34, [2]));
        Assert.Equal("Bert", Assert.Single(this.ledger.Hired(34, [2])).Name);
        Assert.Equal(2, this.ledger.Hired(34, []).Count());
    }

    [Fact]
    public void LeftoversOfThePreviousRetainerAreRecognized()
    {
        this.Look(0, false, Potion(), Potion(200));
        Assert.True(this.ledger.LooksLikeAnother(2, [Potion(), Potion(200)]));
        Assert.False(this.ledger.LooksLikeAnother(1, [Potion(), Potion(200)]));
        Assert.False(this.ledger.LooksLikeAnother(2, [Potion(), Potion(201)]));
        Assert.False(this.ledger.LooksLikeAnother(2, []));
    }

    [Fact]
    public void WhatThePlayerTakesBackIsNoSale()
    {
        this.Look(0, false, Potion(), Potion(200));
        Assert.True(this.Look(0, true, Potion()));
        Assert.False(this.Look(0, true, Potion()));
        this.Look(1, false, Potion());
        Assert.Empty(this.ledger.Sales);
    }

    [Fact]
    public void ChangedPricesAreNoSalesAndKeepTheirAge()
    {
        this.Look(0, false, Potion());
        this.Look(2, false, Potion(90));
        Assert.Empty(this.ledger.Sales);
        var item = Assert.Single(this.ledger.Retainers[1].Items);
        Assert.Equal((90, Day), (item.UnitPrice, item.Since));
    }

    [Fact]
    public void UnloadedContentsAreIgnored()
    {
        this.Look(0, false, Potion(), Potion());
        Assert.False(this.Look(0, true));
        Assert.Equal(2, this.ledger.Retainers[1].Items.Count);
        this.Look(1, false);
        Assert.Equal(2, this.ledger.Sales.Count);
    }

    [Fact]
    public void SurvivesBeingSaved()
    {
        this.Look(0, false, Potion());
        this.Look(1, false);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<SalesLedger>(System.Text.Json.JsonSerializer.Serialize(this.ledger))!;
        Assert.Equal(this.ledger.Sales, loaded.Sales);
        Assert.Equal("Anna", loaded.Retainers[1].Name);
    }
}

public class SwapTests
{
    private readonly CleanupSettings settings = new();

    private List<PlannedListing> Plan(double price) =>
        MarketPlanner.Plan([Advisor.Evaluate(Gear(), Quote(min: price, average: price), this.settings, Context())], this.settings.Market);

    private List<Swap> Suggest(ListedItem old, MarketQuote? quote, double better, int free = 0) => SwapAdvisor.Suggest(
        [new RetainerListings { Name = "Anna", Items = [old] }], this.Plan(better), free, _ => quote, this.settings.Market);

    [Fact]
    public void SwapsWhatHardlySells()
    {
        var old = new ListedItem(7, false, 1, 3000);
        Assert.Equal("Anna", Assert.Single(this.Suggest(old, Quote(average: 3000), 50_000)).Retainer);
        Assert.Empty(this.Suggest(old, Quote(average: 3000), 50_000, free: 1));
        Assert.Empty(this.Suggest(old, Quote(average: 3000), 4000));
        Assert.Empty(this.Suggest(old, null, 50_000));

        // Listed for a fortune, but nobody will ever pay that.
        Assert.Single(this.Suggest(old with { UnitPrice = 9_000_000 }, Quote(average: 3000), 50_000));
        Assert.Single(this.Suggest(old with { UnitPrice = 60_000 }, Quote(average: 60_000, sales: 0), 50_000));
        Assert.Empty(this.Suggest(old with { UnitPrice = 60_000 }, Quote(average: 60_000), 50_000));
    }
}

public class SpacePlannerTests
{
    private static Verdict V(ItemStack stack, CleanupAction action = CleanupAction.Keep, bool isProtected = false, long market = 0) => new()
    {
        Stack = stack,
        Action = action,
        Reason = string.Empty,
        MarketTotal = market,
        VendorTotal = stack.VendorUnitPrice * stack.Quantity,
        Protections = isProtected ? [new Protection(ProtectionKind.Rarity, "Rare")] : [],
    };

    private static SpacePlan Plan(int wanted, List<Verdict> verdicts, List<Verdict>? stored = null, bool startStacks = false, ItemRules? rules = null, Func<ItemStack, bool>? mayMove = null) => SpacePlanner.Plan(
        wanted, verdicts, new Dictionary<GearSlot, int> { [GearSlot.Head] = SpacePlanner.ArmouryReserve + 1 },
        stored is null ? [] : [new StorageView("Anna", 35, false, stored)], rules ?? new ItemRules(), startStacks, _ => true, mayMove ?? (_ => true));

    private static readonly List<Verdict> Bags =
    [
        V(Item(1, quantity: 600, slot: 0)), V(Item(1, quantity: 500, slot: 1)), V(Item(1, quantity: 700, slot: 2)),
        V(Gear(2)), V(Gear(2) with { Slot = 9 }),
        V(Item(3, slot: 3), CleanupAction.Discard), V(Item(4, slot: 4), CleanupAction.Vendor),
        V(Item(5, quantity: 10, slot: 5)), V(Item(6, slot: 6), market: 500), V(Item(7, slot: 7), market: 20), V(Item(8, slot: 8), isProtected: true),
    ];

    [Fact]
    public void GoesFromPainlessToPainful()
    {
        var plan = Plan(7, Bags, [V(Item(5, quantity: 1))]);
        Assert.Equal(
            [SpaceStepKind.Merge, SpaceStepKind.Stow, SpaceStepKind.CleanUp, SpaceStepKind.CleanUp, SpaceStepKind.Store, SpaceStepKind.Consider],
            plan.Steps.Select(s => s.Kind));
        Assert.Equal([1, 1, 1, 1, 1, 2], plan.Steps.Select(s => s.Slots));
        Assert.Equal([CleanupAction.Vendor, CleanupAction.Discard], plan.Steps.Where(s => s.Action is not null).Select(s => s.Action!.Value));
        Assert.Equal(7u, plan.Steps[^1].Items[0].Stack.Def.Id);
        Assert.True(plan.IsEnough);
    }

    [Fact]
    public void LeavesIgnoredPagesAlone()
    {
        var steps = Plan(99, Bags, [V(Item(5, quantity: 1))], mayMove: _ => false).Steps;
        Assert.DoesNotContain(steps, s => s.Kind is SpaceStepKind.Merge or SpaceStepKind.Stow or SpaceStepKind.Store);
        Assert.Equal(2, steps.Count(s => s.Kind == SpaceStepKind.CleanUp));
    }

    [Fact]
    public void StopsWhenThereIsEnoughAndAdmitsWhenThereIsNot()
    {
        Assert.Equal(SpaceStepKind.Merge, Assert.Single(Plan(1, Bags).Steps).Kind);
        var all = Plan(99, Bags);
        Assert.False(all.IsEnough);
        Assert.DoesNotContain(all.Steps.SelectMany(s => s.Items), v => v.Stack.Def.Id == 8);
        var items = all.Steps.SelectMany(s => s.Items).ToList();
        Assert.Equal(items.Count, items.Select(v => (v.Stack.Container, v.Stack.Slot, v.Stack.Def.Id)).Distinct().Count());
    }

    [Fact]
    public void StorageOnlyTakesWhatFits()
    {
        List<Verdict> bags = [V(Item(5, quantity: 10)), V(Item(5, quantity: 990, slot: 1), isProtected: true)];
        List<Verdict> stored = [V(Item(5, quantity: 985))];
        SpaceStep? Store(bool start, ItemRules? rules = null) => Plan(9, [V(Item(5, quantity: 999)), .. bags], stored, start, rules).Steps.FirstOrDefault(s => s.Kind == SpaceStepKind.Store);
        Assert.Equal(1, Store(false)?.Slots);
        Assert.Equal(3, Store(true)?.Slots);
        var locked = new ItemRules();
        locked.Set(5, false, RuleAction.Lock);
        Assert.Null(Store(true, locked));
    }
}

public class NumberInTextTests
{
    [Theory]
    [InlineData("600", 600)]
    [InlineData("up to 6005", 6005)]
    [InlineData("at least 1500 gil", 1500)]
    [InlineData("1,500", 1500)]
    [InlineData("0", 0)]
    [InlineData("no minimum price", null)]
    [InlineData("", null)]
    [InlineData("-5", 5)]
    [InlineData("99999999999999999999999999", 9999)]
    public void ReadsWhatWasTyped(string text, int? expected) => Assert.Equal(expected, NumberInText.Read(text, 9999));
}
