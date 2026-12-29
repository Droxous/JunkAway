using static JunkAway.Core.Tests.TestData;

namespace JunkAway.Core.Tests;

public class DisposalTests
{
    private const uint Weaver = 13;

    private readonly CleanupSettings settings = new();

    private static ItemStack Junk(int seals = 500, int rarity = 2, int itemLevel = 100) =>
        Gear(itemLevel: itemLevel) is var gear ? gear with { Def = gear.Def with { ExpertDeliverySeals = seals, DesynthJobId = Weaver, Rarity = rarity } } : null!;

    private static AdvisorContext Able(float skill = 10, bool deliver = true) =>
        Context() with { CanDeliver = deliver, DesynthSkills = new Dictionary<uint, float> { [Weaver] = skill } };

    private CleanupAction Decide(ItemStack stack, AdvisorContext context, MarketQuote? quote = null) =>
        Advisor.Evaluate(stack, quote ?? Quote(sales: 0), this.settings, context).Action;

    [Fact]
    public void DeliversWhenSealsBeatTheVendor()
    {
        Assert.Equal(CleanupAction.Deliver, this.Decide(Junk(seals: 201), Able()));
        Assert.Equal(CleanupAction.Vendor, this.Decide(Junk(seals: 200), Able()));
        Assert.Equal(CleanupAction.Vendor, this.Decide(Junk(), Able(deliver: false)));
        this.settings.GilPerSeal = 0.1f;
        Assert.Equal(CleanupAction.Vendor, this.Decide(Junk(), Able()));
    }

    [Fact]
    public void ValuablesAreNeitherDeliveredNorDesynthesized()
    {
        var rarelySold = Quote(min: 90_000, average: 90_000, sales: 0);
        this.settings.PolicyFor(ItemKind.Armor).Desynth = true;
        Assert.Equal(CleanupAction.Keep, this.Decide(Junk(), Able(), rarelySold));
        this.settings.PolicyFor(ItemKind.Armor).Vendor = false;
        Assert.Equal(CleanupAction.Keep, this.Decide(Junk(), Able(), rarelySold));
    }

    [Fact]
    public void MarketWinsUnlessSealsAreWorthMore()
    {
        var quote = Quote(min: 3000, average: 3000);
        Assert.Equal(CleanupAction.Market, this.Decide(Junk(), Able(), quote));
        this.settings.GilPerSeal = 10;
        Assert.Equal(CleanupAction.Deliver, this.Decide(Junk(), Able(), quote));
    }

    [Fact]
    public void DesynthesisIsOptInAndCanStopWhenNothingIsLeftToLearn()
    {
        Assert.Equal(CleanupAction.Deliver, this.Decide(Junk(), Able()));
        this.settings.PolicyFor(ItemKind.Armor).Desynth = true;
        Assert.Equal(CleanupAction.Desynth, this.Decide(Junk(), Able(skill: 150)));
        this.settings.DesynthOnlyForSkill = true;
        Assert.Equal(CleanupAction.Desynth, this.Decide(Junk(), Able(skill: 149.9f)));
        Assert.Equal(CleanupAction.Deliver, this.Decide(Junk(), Able(skill: 150)));
        Assert.Equal(CleanupAction.Vendor, this.Decide(Junk(), Context()));
    }

    [Theory]
    [InlineData(RuleAction.Deliver, CleanupAction.Deliver)]
    [InlineData(RuleAction.Desynth, CleanupAction.Desynth)]
    public void RulesNeedTheAbilityAndNeverBeatHardProtections(RuleAction rule, CleanupAction expected)
    {
        this.settings.Rules.Set(100, false, rule);
        Assert.Equal(expected, this.Decide(Junk(), Able()));
        Assert.Equal(CleanupAction.Keep, this.Decide(Junk(), Context()));
        Assert.Equal(CleanupAction.Keep, this.Decide(Gear(), Able()));
        Assert.Equal(CleanupAction.Keep, this.Decide(Junk() with { Gearsets = ["Paladin"] }, Able()));
    }

    [Fact]
    public void AetherialGearIsNotRare()
    {
        Assert.Equal(CleanupAction.Deliver, this.Decide(Junk(rarity: 7), Able()));
        Assert.Equal(CleanupAction.Keep, this.Decide(Junk(rarity: 3), Able()));
    }

    [Fact]
    public void OldSettingsLearnAboutDeliveries()
    {
        this.settings.Policies[ItemKind.Armor] = new KindPolicy { Vendor = true };
        this.settings.Policies[ItemKind.Weapon] = new KindPolicy();
        this.settings.Policies[ItemKind.Treasure] = new KindPolicy { Vendor = true };
        this.settings.EnableDeliveries();
        Assert.True(this.settings.PolicyFor(ItemKind.Armor).Deliver);
        Assert.False(this.settings.PolicyFor(ItemKind.Weapon).Deliver);
        Assert.False(this.settings.PolicyFor(ItemKind.Treasure).Deliver);
    }
}

public class ReserveTests
{
    private readonly CleanupSettings settings = new();

    private List<Verdict> Evaluate(int keep, RuleAction rule, params ItemStack[] stacks)
    {
        this.settings.Rules.SetAmountToKeep(200, keep);
        this.settings.Rules.Set(200, false, rule);
        return Advisor.Reserve(stacks.Select(s => Advisor.Evaluate(s, Quote(min: 1000, average: 1000), this.settings, Context())).ToList(), this.settings.Rules);
    }

    [Theory]
    [InlineData(20, 99, 79)]
    [InlineData(99, 99, 0)]
    [InlineData(150, 99, 0)]
    [InlineData(0, 99, 99)]
    public void KeepsTheAmountOfASingleStack(int keep, int have, int sold)
    {
        var verdict = Assert.Single(this.Evaluate(keep, RuleAction.Vendor, Item(quantity: have, vendor: 5)));
        Assert.Equal(sold == 0 ? CleanupAction.Keep : CleanupAction.Vendor, verdict.Action);
        Assert.Equal(sold * 5, verdict.Value);
    }

    /// <summary>However the item is spread, at least the wanted amount stays and never more is sold than there is to spare.</summary>
    [Fact]
    public void AddsUpOverManyStacks()
    {
        var random = new Random(1);
        for (var round = 0; round < 500; round++)
        {
            var stacks = Enumerable.Range(0, random.Next(1, 6)).Select(i => Item(quantity: random.Next(1, 100), slot: i, hq: random.Next(3) == 0)).ToArray();
            var keep = random.Next(0, 250);
            this.settings.Rules.Set(200, true, random.Next(2) == 0 ? RuleAction.Vendor : null);
            var verdicts = this.Evaluate(keep, RuleAction.Vendor, stacks);
            var total = stacks.Sum(s => s.Quantity);
            var leaving = verdicts.Where(v => v.Action != CleanupAction.Keep).Sum(v => v.Quantity);
            var free = verdicts.Where(v => v.Rule is not null).Sum(v => v.Stack.Quantity);
            Assert.Equal(Math.Min(free, Math.Max(0, total - keep)), leaving);
            Assert.All(verdicts, v => Assert.InRange(v.Reserved, 0, v.Stack.Quantity - 1));
        }
    }

    [Fact]
    public void OnlyTheSpareUnitsAreListed()
    {
        var verdicts = this.Evaluate(30, RuleAction.Market, Item(quantity: 100));
        Assert.Equal(70, MarketPlanner.Plan(verdicts, this.settings.Market).Sum(l => l.Quantity));
    }
}

public class StoragePlannerTests
{
    private readonly ItemRules rules = new();

    private Transfer? Next(ItemStack[] bags, ItemStack[] stored, bool canStartStack = false) =>
        StoragePlanner.Next(bags, stored, this.rules, s => s.Slot != 9, canStartStack);

    [Fact]
    public void TopsUpTheFullestStackOnly()
    {
        var transfer = this.Next([Item(quantity: 50)], [Item(quantity: 10, slot: 1), Item(quantity: 980, slot: 2)])!;
        Assert.Equal((2, 19, false), (transfer.To!.Slot, transfer.Quantity, transfer.IsWholeStack));
        Assert.Null(this.Next([Item(quantity: 50)], [Item(quantity: 999)]));
        Assert.Null(this.Next([Item(quantity: 50)], []));
        Assert.Null(this.Next([Item(quantity: 50)], [], canStartStack: true));
        Assert.Null(this.Next([Item(quantity: 50)], [Item(quantity: 999)], canStartStack: true)!.To);
    }

    [Fact]
    public void QualitiesDoNotMix() => Assert.Null(this.Next([Item(quantity: 50, hq: true)], [Item(quantity: 10)]));

    [Fact]
    public void LeavesLockedPinnedAndWantedItems()
    {
        Assert.Null(this.Next([Item(quantity: 50, slot: 9)], [Item(quantity: 10)]));
        this.rules.SetAmountToKeep(200, 60);
        Assert.Equal(20, this.Next([Item(quantity: 50), Item(quantity: 30, slot: 9)], [Item(quantity: 10)])!.Quantity);
        Assert.Null(this.Next([Item(quantity: 50)], [Item(quantity: 10)]));
        this.rules.SetAmountToKeep(200, 0);
        this.rules.Set(200, false, RuleAction.Lock);
        Assert.Null(this.Next([Item(quantity: 50)], [Item(quantity: 10)]));
    }
}

public class RuleShareTests
{
    private static readonly Func<uint, bool> Known = id => id is > 0 and < 50_000;

    private static ItemRules Sample()
    {
        var rules = new ItemRules();
        rules.Set(100, false, RuleAction.Lock);
        rules.Set(200, true, RuleAction.Market);
        rules.Entries[ItemRules.Key(200, true)].MinUnitPrice = 1234;
        rules.Set(300, false, RuleAction.Desynth);
        rules.SetAmountToKeep(400, 20);
        return rules;
    }

    [Fact]
    public void SurvivesTheTrip()
    {
        var copy = RuleShare.Import($"  {RuleShare.Export(Sample())}\n", Known)!;
        Assert.True(copy.IsLocked(100));
        Assert.Equal((RuleAction.Market, 1234), (copy.Find(200, true)!.Action, copy.Find(200, true)!.MinUnitPrice));
        Assert.Equal(RuleAction.Desynth, copy.Find(300, false)!.Action);
        Assert.Equal(20, copy.AmountToKeep(400));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("JunkAway1:")]
    [InlineData("JunkAway1:not base64!")]
    [InlineData("JunkAway1:aGVsbG8=")]
    public void RejectsAnythingElse(string? text) => Assert.Null(RuleShare.Import(text, Known));

    private static string Pack(string json)
    {
        using var output = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(output, System.IO.Compression.CompressionLevel.Fastest))
            gzip.Write(System.Text.Encoding.UTF8.GetBytes(json));
        return "JunkAway1:" + Convert.ToBase64String(output.ToArray());
    }

    [Fact]
    public void LeavesOutWhatMakesNoSense()
    {
        var rules = RuleShare.Import(Pack("""{"Rules":{"1":[99,0],"2":[1],"3":null,"60000":[3,0],"5":[2,-7],"6":[-1,0]},"Keep":{"7":-3,"8":2000000000,"60000":5}}"""), Known)!;
        Assert.Equal([5u], rules.Entries.Keys);
        Assert.Equal(0, rules.Entries[5].MinUnitPrice);
        Assert.Equal([8u], rules.KeepAtLeast.Keys);
        Assert.Equal(ItemRules.MaxAmountToKeep, rules.AmountToKeep(8));
        Assert.Null(RuleShare.Import(Pack("null"), Known));
        Assert.Null(RuleShare.Import(Pack("[1]"), Known));
        Assert.Null(RuleShare.Import(Pack(new string(' ', 5_000_000) + "{}"), Known));
    }

    [Fact]
    public void MergingNeverRemovesOwnLocksOrLowersAmounts()
    {
        var mine = new ItemRules();
        mine.Set(200, false, RuleAction.Lock);
        mine.Set(300, false, RuleAction.Vendor);
        mine.SetAmountToKeep(400, 50);
        var theirs = Sample();
        Assert.Equal(1, RuleShare.CountConflicts(mine, theirs));
        RuleShare.Merge(mine, theirs);
        Assert.True(mine.IsLocked(200));
        Assert.True(mine.IsLocked(100));
        Assert.Equal(RuleAction.Desynth, mine.Find(300, false)!.Action);
        Assert.Equal(50, mine.AmountToKeep(400));
    }
}

public class RemovingRulesTests
{
    private readonly ItemRules rules = new();

    [Fact]
    public void RemovesManyAndBringsThemBack()
    {
        this.rules.Set(1, false, RuleAction.Lock);
        this.rules.Set(2, true, RuleAction.Market);
        this.rules.Set(3, false, RuleAction.Vendor);
        this.rules.SetAmountToKeep(2, 20);
        this.rules.SetAmountToKeep(4, 5);

        var removed = this.rules.Remove([ItemRules.Key(1, false), ItemRules.Key(2, true), ItemRules.Key(4, false)]);
        Assert.Equal([3u], this.rules.Entries.Keys);
        Assert.Empty(this.rules.KeepAtLeast);

        this.rules.Restore(removed);
        Assert.True(this.rules.IsLocked(1));
        Assert.Equal(RuleAction.Market, this.rules.Find(2, true)!.Action);
        Assert.Equal((20, 5), (this.rules.AmountToKeep(2), this.rules.AmountToKeep(4)));
    }

    [Fact]
    public void AnAmountStaysWhileTheOtherQualityHasARule()
    {
        this.rules.Set(2, true, RuleAction.Market);
        this.rules.Set(2, false, RuleAction.Vendor);
        this.rules.SetAmountToKeep(2, 20);
        this.rules.Remove([ItemRules.Key(2, true)]);
        Assert.Equal(20, this.rules.AmountToKeep(2));
        this.rules.Remove([ItemRules.Key(2, false)]);
        Assert.Equal(0, this.rules.AmountToKeep(2));
    }

    [Fact]
    public void NewerDecisionsSurviveUndo()
    {
        this.rules.Set(1, false, RuleAction.Lock);
        this.rules.Set(2, true, RuleAction.Vendor);
        this.rules.Set(3, false, RuleAction.Vendor);
        this.rules.Set(3, true, RuleAction.Market);
        var removed = this.rules.Remove(this.rules.Entries.Keys);
        Assert.Empty(this.rules.Entries);

        this.rules.Set(1, true, RuleAction.Discard);
        this.rules.Set(2, false, RuleAction.Lock);
        this.rules.Restore(removed);
        Assert.False(this.rules.IsLocked(1));
        Assert.True(this.rules.IsLocked(2));
        Assert.Null(this.rules.Entries.GetValueOrDefault(ItemRules.Key(2, true)));
        Assert.Equal((RuleAction.Vendor, RuleAction.Market), (this.rules.Find(3, false)!.Action, this.rules.Find(3, true)!.Action));
    }
}
