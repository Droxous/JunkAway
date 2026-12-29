using static JunkAway.Core.Tests.TestData;

namespace JunkAway.Core.Tests;

public class OrganizerTests
{
    private const int Slots = 140;
    private const string Empty = "-";

    private static List<PlacedItem> Place(params (int Index, ItemStack Stack)[] items) => items.Select(i => new PlacedItem(i.Index, i.Stack)).ToList();

    private static List<string> Names(Arrangement arrangement, List<PlacedItem> items)
    {
        Assert.True(Organizer.IsPermutation(arrangement.Sources));
        var names = items.ToDictionary(i => i.Index, i => i.Stack.Def.Name);
        return arrangement.Sources.Select(s => names.GetValueOrDefault(s, Empty)).ToList();
    }

    [Fact]
    public void GroupsFollowTheConfiguredOrder()
    {
        var items = Place(
            (0, Item(1, "Materia X", ItemKind.Materia)),
            (7, Item(2, "Stew", ItemKind.Food)),
            (20, Item(3, "Materia IX", ItemKind.Materia)),
            (90, Gear(4, "Helm", jobs: "PLD")),
            (139, Gear(5, "Hood", jobs: "WHM")));
        var names = Names(Organizer.ArrangeInventory(items, Slots, OrganizeSettings.CreateDefault(), Jobs), items);
        Assert.Equal(["Helm", "Hood", "Stew", "Materia IX", "Materia X", Empty], names[..6]);
    }

    [Fact]
    public void BreaksAlignToRowsAndPages()
    {
        var settings = new OrganizeSettings
        {
            Groups =
            [
                new() { Kind = ItemKind.Food },
                new() { Kind = ItemKind.Materia, Start = GroupStart.NewRow },
                new() { Kind = ItemKind.Dye, Start = GroupStart.NewPage },
            ],
        };
        var items = Place((3, Item(1, "Food", ItemKind.Food)), (4, Item(2, "Materia", ItemKind.Materia)), (5, Item(3, "Dye", ItemKind.Dye)), (6, Item(4, "Other")));
        var names = Names(Organizer.ArrangeInventory(items, Slots, settings, Jobs), items);
        Assert.Equal("Food", names[0]);
        Assert.Equal("Materia", names[5]);
        Assert.Equal("Dye", names[35]);
        Assert.Equal("Other", names[36]);
    }

    [Fact]
    public void FullBagsDropBreaksInsteadOfItems()
    {
        var settings = OrganizeSettings.CreateDefault();
        settings.Groups.ForEach(g => g.Start = GroupStart.NewPage);
        var kinds = new[] { ItemKind.Food, ItemKind.Materia, ItemKind.Dye, ItemKind.Misc, ItemKind.Medicine };
        var items = Enumerable.Range(0, Slots).Select(i => new PlacedItem(i, Item((uint)i + 1, $"I{i}", kinds[i % 5], slot: i))).ToList();
        var names = Names(Organizer.ArrangeInventory(items, Slots, settings, Jobs), items);
        Assert.DoesNotContain(Empty, names);
    }

    [Fact]
    public void IgnoredPagesStayUntouched()
    {
        var settings = new OrganizeSettings { IgnoredPages = [0] };
        var items = Place((3, Item(1, "Mine", ItemKind.Food)), (100, Item(2, "Loose", ItemKind.Food)));
        var arrangement = Organizer.ArrangeInventory(items, Slots, settings, Jobs);
        var names = Names(arrangement, items);
        Assert.Equal(Enumerable.Range(0, 35), arrangement.Sources[..35]);
        Assert.Equal("Loose", names[35]);
        Assert.Equal(1, arrangement.MovedItems(items));
    }

    [Fact]
    public void JobGroupsAndPriorityJobsComeFirst()
    {
        var items = Place((0, Gear(1, "Tank", jobs: ["PLD", "WAR"])), (1, Gear(2, "Heal", jobs: "WHM")), (2, Gear(3, "Everyone", jobs: ["PLD", "WHM", "MIN"])));
        var settings = OrganizeSettings.CreateDefault();
        settings.Groups.Insert(0, new() { Type = OrganizeGroupType.Job, JobId = 24, Sort = OrganizeSort.Gear });
        Assert.Equal(["Heal", "Tank", "Everyone"], Names(Organizer.ArrangeInventory(items, Slots, settings, Jobs), items)[..3]);

        settings = new() { PriorityJobs = [24] };
        Assert.Equal(["Heal", "Tank", "Everyone"], Names(Organizer.ArrangeArmoury(items, 50, settings, Jobs), items)[..3]);
    }

    [Fact]
    public void ArmouryPutsGearsetItemsFirstThenHighestItemLevel()
    {
        var items = Place(
            (0, Gear(1, "Low", itemLevel: 10)),
            (1, Gear(2, "High", itemLevel: 90)),
            (30, Gear(3, "Set", itemLevel: 50) with { Gearsets = ["PLD"] }));
        Assert.Equal(["Set", "High", "Low"], Names(Organizer.ArrangeArmoury(items, 35, new(), Jobs), items)[..3]);
    }

    [Fact]
    public void OrganizingTwiceChangesNothing()
    {
        var random = new Random(1);
        for (var run = 0; run < 200; run++)
        {
            var kinds = Enum.GetValues<ItemKind>();
            var settings = OrganizeSettings.CreateDefault();
            settings.Groups.ForEach(g => g.Start = (GroupStart)random.Next(3));
            if (random.Next(2) == 0)
                settings.IgnoredPages.Add(random.Next(4));
            var indices = Enumerable.Range(0, Slots).ToArray();
            random.Shuffle(indices);
            var items = indices.Take(random.Next(Slots + 1))
                .Select(i => new PlacedItem(i, Item((uint)random.Next(1, 40), $"Item {random.Next(5)}", kinds[random.Next(kinds.Length)], random.Next(1, 99), slot: i)))
                .ToList();

            var first = Organizer.ArrangeInventory(items, Slots, settings, Jobs);
            Assert.True(Organizer.IsPermutation(first.Sources));
            var bySource = items.ToDictionary(i => i.Index, i => i.Stack);
            var moved = first.Sources
                .Select((source, target) => (source, target))
                .Where(m => bySource.ContainsKey(m.source))
                .Select(m => new PlacedItem(m.target, bySource[m.source]))
                .ToList();
            Assert.Equal(items.Count, moved.Count);
            Assert.Equal(0, Organizer.ArrangeInventory(moved, Slots, settings, Jobs).MovedItems(moved));
        }
    }

    [Fact]
    public void MergesOnlyPartialStacksOfTheSameQuality()
    {
        Assert.Null(Organizer.FindMerge([Item(1, quantity: 999, slot: 0), Item(1, quantity: 5, slot: 1), Item(1, quantity: 5, slot: 2, hq: true)]));
        var merge = Organizer.FindMerge([Item(1, quantity: 50, slot: 0), Item(1, quantity: 5, slot: 1)]);
        Assert.Equal((5, 50), (merge!.Value.From.Quantity, merge.Value.To.Quantity));
    }

    [Fact]
    public void ComparerStaysConsistentForMixedNames()
    {
        string[] names = ["9", "10", "1a", "V", "Vest", "X", "Savage Aim Materia IX", "Savage Aim Materia X", "Grade 8 Tincture", "Grade 10 Tincture"];
        foreach (var a in names)
        foreach (var b in names)
        foreach (var c in names)
        {
            if (ItemComparer.CompareNames(a, b) < 0 && ItemComparer.CompareNames(b, c) < 0)
                Assert.True(ItemComparer.CompareNames(a, c) < 0, $"{a} < {b} < {c}");
        }
    }
}
