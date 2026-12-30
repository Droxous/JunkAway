using Newtonsoft.Json;

namespace JunkAway.Core.Tests;

/// <summary>Dalamud stores plugin configurations with Json.NET and these options.</summary>
public class PersistenceTests
{
    private static T RoundTrip<T>(T value) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value, Formatting.Indented, new JsonSerializerSettings
    {
        TypeNameAssemblyFormatHandling = TypeNameAssemblyFormatHandling.Simple,
        TypeNameHandling = TypeNameHandling.Objects,
    }))!;

    [Fact]
    public void OrganizeGroupsDoNotMultiply()
    {
        var settings = OrganizeSettings.CreateDefault();
        settings.PriorityJobs.Add(19);
        settings.IgnoredPages.Add(3);
        var loaded = RoundTrip(RoundTrip(settings));
        Assert.Equal(settings.Groups.Count, loaded.Groups.Count);
        Assert.Equal(settings.Groups.Select(g => (g.Type, g.Kind, g.Role, g.Sort)), loaded.Groups.Select(g => (g.Type, g.Kind, g.Role, g.Sort)));
        Assert.Equal([19u], loaded.PriorityJobs);
        Assert.Contains(3, loaded.IgnoredPages);
    }

    [Fact]
    public void GroupRulesSurviveWithoutMultiplying()
    {
        var settings = new CleanupSettings { LevelingRange = 0, DesynthWhenWorthIt = false };
        settings.Rules.Groups.Add(new GroupRule { Action = RuleAction.Deliver, OnlyGear = true, Rarity = 2, MaxItemLevel = 600 });
        settings.Rules.Groups.Add(new GroupRule { Action = RuleAction.Lock, Enabled = false, Kind = ItemKind.Food, Name = "map", Hq = false });
        var loaded = RoundTrip(RoundTrip(settings));
        Assert.Equal(2, loaded.Rules.Groups.Count);
        Assert.All(settings.Rules.Groups.Zip(loaded.Rules.Groups), pair => Assert.True(pair.First.IsSameAs(pair.Second) && pair.First.Enabled == pair.Second.Enabled));
        Assert.Equal((0, false), (loaded.LevelingRange, loaded.DesynthWhenWorthIt));
    }

    [Fact]
    public void LocksSurvive()
    {
        var settings = new CleanupSettings();
        settings.Rules.Set(100, true, RuleAction.Lock);
        settings.Rules.Set(200, true, RuleAction.Market);
        settings.Rules.Entries[ItemRules.Key(200, true)].MinUnitPrice = 77;
        settings.PolicyFor(ItemKind.Food).Vendor = true;
        var loaded = RoundTrip(settings);
        Assert.True(loaded.Rules.IsLocked(100));
        Assert.Equal(77, loaded.Rules.Find(200, true)!.MinUnitPrice);
        Assert.True(loaded.PolicyFor(ItemKind.Food).Vendor);
    }
}
