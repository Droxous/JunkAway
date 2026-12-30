using static JunkAway.Core.Tests.TestData;

namespace JunkAway.Core.Tests;

public class AdvisorTests
{
    private readonly CleanupSettings settings = new();

    private Verdict Evaluate(ItemStack stack, MarketQuote? quote = null, params GearsetInfo[] gearsets) =>
        Advisor.Evaluate(stack, quote, this.settings, Context(gearsets));

    [Fact]
    public void WorthlessOldGearGoesToTheVendor()
    {
        var verdict = this.Evaluate(Gear(), Quote());
        Assert.Equal(CleanupAction.Vendor, verdict.Action);
        Assert.Equal(200, verdict.Value);
    }

    [Fact]
    public void ValuableGearGoesToTheMarket()
    {
        var verdict = this.Evaluate(Gear(), Quote(min: 50_001, average: 45_000));
        Assert.Equal(CleanupAction.Market, verdict.Action);
        Assert.Equal(50_000, verdict.Price!.UnitPrice);
        Assert.Equal(47_500, verdict.MarketTotal);
    }

    [Theory]
    [InlineData(RuleAction.Vendor)]
    [InlineData(RuleAction.Market)]
    [InlineData(RuleAction.Discard)]
    public void NoRuleOverridesAGearset(RuleAction action)
    {
        var stack = Gear() with { Gearsets = ["Paladin"] };
        this.settings.Rules.Set(stack.Def.Id, stack.IsHq, action);
        var verdict = this.Evaluate(stack, Quote(min: 1_000_000, average: 1_000_000));
        Assert.Equal(CleanupAction.Keep, verdict.Action);
        Assert.True(verdict.IsHardProtected);
        Assert.Contains("Paladin", verdict.Reason);
    }

    [Theory]
    [InlineData(BagArea.Equipped, ItemKind.Armor)]
    [InlineData(BagArea.Armoury, ItemKind.SoulCrystal)]
    [InlineData(BagArea.Inventory, ItemKind.Currency)]
    [InlineData(BagArea.Inventory, ItemKind.Crystal)]
    public void NoRuleOverridesOtherHardProtections(BagArea area, ItemKind kind)
    {
        var gear = Gear();
        var stack = gear with { Area = area, Def = gear.Def with { Kind = kind } };
        this.settings.Rules.Set(stack.Def.Id, stack.IsHq, RuleAction.Discard);
        Assert.Equal(CleanupAction.Keep, this.Evaluate(stack).Action);
    }

    [Fact]
    public void LockingOneQualityProtectsBoth()
    {
        this.settings.Rules.Set(100, false, RuleAction.Vendor);
        this.settings.Rules.Set(100, true, RuleAction.Lock);
        foreach (var hq in new[] { true, false })
            Assert.Equal("Locked by you", this.Evaluate(Gear() with { IsHq = hq }, Quote()).Reason);
    }

    [Fact]
    public void SellingNormalQualityDoesNotAffectHighQuality()
    {
        this.settings.Rules.Set(200, false, RuleAction.Vendor);
        Assert.Equal(CleanupAction.Vendor, this.Evaluate(Item()).Action);
        Assert.Equal(CleanupAction.Keep, this.Evaluate(Item(hq: true)).Action);
    }

    [Fact]
    public void UnlockingRemovesTheLock()
    {
        this.settings.Rules.Set(200, true, RuleAction.Lock);
        this.settings.Rules.Set(200, true, null);
        Assert.Empty(this.settings.Rules.Entries);
    }

    [Fact]
    public void GearIsNotSoldBeforeItsPriceIsKnown()
    {
        var verdict = this.Evaluate(Gear());
        Assert.Equal(CleanupAction.Keep, verdict.Action);
        Assert.Contains("not checked", verdict.Reason);
    }

    [Theory]
    [InlineData(0.01, 1, "rarely sells")]
    [InlineData(5, 500, "outdated")]
    public void ValuableItemsAreKeptWhenTheyCannotBeListedSensibly(double sales, double age, string reason)
    {
        var verdict = this.Evaluate(Gear(), Quote(min: 50_000, average: 50_000, sales: sales, ageHours: age));
        Assert.Equal(CleanupAction.Keep, verdict.Action);
        Assert.Contains(reason, verdict.Reason);
    }

    [Theory]
    [InlineData(5_000, "far more")]
    [InlineData(2_500, "x the vendor price")]
    [InlineData(500, "too little to list")]
    [InlineData(250, "hardly pays more")]
    [InlineData(100, "vendor pays the most")]
    public void ReasonsCompareMarketAndVendor(int price, string reason) =>
        Assert.Contains(reason, this.Evaluate(Gear(), Quote(min: price, average: price)).Reason);

    [Fact]
    public void ValuableItemsAreNotVendoredWhenMarketIsOffForTheirKind()
    {
        this.settings.PolicyFor(ItemKind.Armor).Market = false;
        Assert.Equal(CleanupAction.Keep, this.Evaluate(Gear(), Quote(min: 50_000, average: 50_000)).Action);
    }

    [Fact]
    public void UpgradesAreKeptOnlyForJobsThatCanWearThem()
    {
        var weak = Gearset(24, 80, (GearSlot.Head, 80));
        Assert.Contains(this.Evaluate(Gear(jobs: "WHM"), Quote(), weak).Protections, p => p.Kind == ProtectionKind.Upgrade);
        Assert.DoesNotContain(this.Evaluate(Gear(jobs: "PLD"), Quote(), weak).Protections, p => p.Kind == ProtectionKind.Upgrade);

        var tooLow = Gear(jobs: "BLM");
        tooLow = tooLow with { Def = tooLow.Def with { EquipLevel = 60 } };
        Assert.DoesNotContain(
            this.Evaluate(tooLow, Quote(), Gearset(25, 80, (GearSlot.Head, 80))).Protections,
            p => p.Kind == ProtectionKind.Upgrade);
    }

    [Fact]
    public void GearForAJobWithoutAGearsetIsKept()
    {
        // The settings for released gear are off, and only the paladin has a gear set.
        var best = Gearset(19, 700, (GearSlot.Head, 700));
        var gear = Gear(jobs: "WHM");
        Assert.Contains(this.Evaluate(gear with { Def = gear.Def with { EquipLevel = 85 } }, Quote(), best).Protections, p => p.Kind == ProtectionKind.Upgrade);
        Assert.DoesNotContain(this.Evaluate(gear with { Def = gear.Def with { EquipLevel = 20 } }, Quote(), best).Protections, p => p.Kind == ProtectionKind.Upgrade);
    }

    [Fact]
    public void GearCloseToTheBestSetIsKept()
    {
        var best = Gearset(19, 700, (GearSlot.Head, 700));
        Assert.Equal(CleanupAction.Keep, this.Evaluate(Gear(itemLevel: 680), Quote(), best).Action);
        Assert.Equal(CleanupAction.Vendor, this.Evaluate(Gear(itemLevel: 600), Quote(), best).Action);
    }

    public static TheoryData<string, ProtectionKind> SoftCases => new()
    {
        { "materia", ProtectionKind.Melded },
        { "spiritbond", ProtectionKind.Spiritbound },
        { "glamour", ProtectionKind.Personalized },
        { "unlearned", ProtectionKind.Unlearned },
        { "armoire", ProtectionKind.Armoire },
        { "rare", ProtectionKind.Rarity },
        { "unique", ProtectionKind.UniqueUntradable },
        { "exchange", ProtectionKind.ExchangeCurrency },
        { "collectable", ProtectionKind.Collectable },
    };

    [Theory]
    [MemberData(nameof(SoftCases))]
    public void SoftProtectionsStopAutomaticSalesButNotRules(string what, ProtectionKind expected)
    {
        var stack = Gear();
        stack = what switch
        {
            "materia" => stack with { MateriaCount = 2 },
            "spiritbond" => stack with { Spiritbond = ItemStack.FullSpiritbond },
            "glamour" => stack with { Personalized = true },
            "unlearned" => stack with { Unlearned = true },
            "armoire" => stack with { Def = stack.Def with { ArmoireStorable = true } },
            "rare" => stack with { Def = stack.Def with { Rarity = 3 } },
            "unique" => stack with { Def = stack.Def with { Unique = true, Untradable = true } },
            "exchange" => stack with { Def = stack.Def with { ExchangeCurrency = true } },
            _ => stack with { IsCollectable = true },
        };

        var automatic = this.Evaluate(stack, Quote());
        Assert.Equal(CleanupAction.Keep, automatic.Action);
        Assert.Equal(expected, Assert.Single(automatic.Protections).Kind);

        this.settings.Rules.Set(stack.Def.Id, stack.IsHq, RuleAction.Vendor);
        Assert.Equal(CleanupAction.Vendor, this.Evaluate(stack, Quote()).Action);
    }

    [Fact]
    public void WornGearIsNeverListed()
    {
        var stack = Gear() with { Spiritbond = 10 };
        this.settings.Rules.Set(stack.Def.Id, false, RuleAction.Market);
        Assert.Equal(CleanupAction.Keep, this.Evaluate(stack, Quote(min: 50_000, average: 50_000)).Action);
    }

    [Fact]
    public void IndisposableItemsAreNeverDiscarded()
    {
        var item = Item();
        item = item with { Def = item.Def with { Indisposable = true } };
        this.settings.Rules.Set(200, false, RuleAction.Discard);
        Assert.Equal(CleanupAction.Keep, this.Evaluate(item).Action);
    }

    [Fact]
    public void NothingIsDiscardedByDefault()
    {
        foreach (var kind in Enum.GetValues<ItemKind>())
        {
            var item = Item(kind: kind, vendor: 0);
            item = item with { Def = item.Def with { Marketable = false } };
            Assert.Equal(CleanupAction.Keep, this.Evaluate(item).Action);
        }
    }

    [Fact]
    public void AutomaticDiscardNeverHitsSellableItems()
    {
        this.settings.PolicyFor(ItemKind.Misc).Discard = true;
        var worthless = Item(vendor: 0);
        worthless = worthless with { Def = worthless.Def with { Marketable = false } };
        Assert.Equal(CleanupAction.Discard, this.Evaluate(worthless).Action);
        Assert.Equal(CleanupAction.Keep, this.Evaluate(Item(vendor: 5), Quote()).Action);
        Assert.Equal(CleanupAction.Keep, this.Evaluate(Item(vendor: 0), Quote()).Action);
    }

    [Fact]
    public void MinimumPriceOfARuleIsRespected()
    {
        this.settings.Rules.Set(200, false, RuleAction.Market);
        this.settings.Rules.Entries[200].MinUnitPrice = 900;
        Assert.Equal(900, this.Evaluate(Item(), Quote(min: 100, average: 100)).Price!.UnitPrice);
    }
}
