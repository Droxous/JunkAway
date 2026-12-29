using System.Numerics;

namespace JunkAway.Core;

public enum OrganizeGroupType
{
    Kind,
    Role,
    Job,
    Gearset,
    NameContains,
}

public enum OrganizeSort
{
    /// <summary>Job, then equipment slot, then item level.</summary>
    Gear,
    Category,
    Name,
    ItemLevel,
    Quantity,
    VendorValue,
}

public enum GroupStart
{
    Flow,
    NewRow,
    NewPage,
}

/// <summary>A block of items that belong together. An item joins the first enabled group that accepts it.</summary>
public sealed class OrganizeGroup
{
    public OrganizeGroupType Type { get; set; }

    public ItemKind Kind { get; set; }

    public JobRole Role { get; set; }

    public uint JobId { get; set; }

    public string Text { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public OrganizeSort Sort { get; set; } = OrganizeSort.Category;

    public bool Descending { get; set; }

    public GroupStart Start { get; set; } = GroupStart.Flow;

    public bool Accepts(ItemStack stack, IReadOnlyDictionary<uint, JobInfo> jobs)
    {
        var def = stack.Def;
        return this.Type switch
        {
            OrganizeGroupType.Kind => def.Kind == this.Kind,
            OrganizeGroupType.Role => def.IsGear && Organizer.RoleOf(def, jobs) == this.Role,
            OrganizeGroupType.Job => def.IsGear
                && jobs.TryGetValue(this.JobId, out var job)
                && (def.JobMask & job.Mask) != 0
                && Organizer.RoleOf(def, jobs) == job.Role,
            OrganizeGroupType.Gearset => stack.Gearsets.Count > 0,
            OrganizeGroupType.NameContains => this.Text.Length > 0 && def.Name.Contains(this.Text, StringComparison.CurrentCultureIgnoreCase),
            _ => false,
        };
    }

    public string Label(IReadOnlyDictionary<uint, JobInfo> jobs) => this.Type switch
    {
        OrganizeGroupType.Kind => this.Kind.Label(),
        OrganizeGroupType.Role => this.Role switch
        {
            JobRole.Tank => "Tank gear",
            JobRole.Healer => "Healer gear",
            JobRole.Melee => "Melee gear",
            JobRole.Ranged => "Physical ranged gear",
            JobRole.Caster => "Caster gear",
            JobRole.Crafter => "Crafter gear",
            JobRole.Gatherer => "Gatherer gear",
            _ => "Gear for several roles",
        },
        OrganizeGroupType.Job => jobs.TryGetValue(this.JobId, out var job) ? $"{job.Abbreviation} gear" : "Job gear",
        OrganizeGroupType.Gearset => "Gear set items",
        _ => this.Text.Length > 0 ? $"Name contains \"{this.Text}\"" : "Name contains ...",
    };
}

public sealed class OrganizeSettings
{
    /// <summary>
    /// Starts out empty on purpose. The configuration loader appends to lists, so defaults given here would pile up with every load.
    /// </summary>
    public List<OrganizeGroup> Groups { get; set; } = [];

    /// <summary>Zero-based inventory pages that are left exactly as they are.</summary>
    public HashSet<int> IgnoredPages { get; set; } = [];

    public bool ArmouryGearsetsFirst { get; set; } = true;

    public OrganizeSort ArmourySort { get; set; } = OrganizeSort.Gear;

    /// <summary>Jobs whose gear comes first, in this order.</summary>
    public List<uint> PriorityJobs { get; set; } = [];

    public static OrganizeSettings CreateDefault() => new() { Groups = DefaultGroups() };

    public static List<OrganizeGroup> DefaultGroups()
    {
        JobRole[] roles =
        [
            JobRole.Tank, JobRole.Healer, JobRole.Melee, JobRole.Ranged, JobRole.Caster, JobRole.Crafter, JobRole.Gatherer, JobRole.None,
        ];
        ItemKind[] kinds =
        [
            ItemKind.Food, ItemKind.Medicine, ItemKind.Materia, ItemKind.Material, ItemKind.Ingredient, ItemKind.Dye,
            ItemKind.FishingTackle, ItemKind.Gardening, ItemKind.Furnishing, ItemKind.Minion, ItemKind.Card, ItemKind.Orchestrion,
            ItemKind.VesselPart, ItemKind.Seasonal, ItemKind.Outfit, ItemKind.Treasure, ItemKind.Misc,
        ];

        var groups = roles
            .Select(role => new OrganizeGroup { Type = OrganizeGroupType.Role, Role = role, Sort = OrganizeSort.Gear })
            .ToList();
        groups.AddRange(kinds.Select(kind => new OrganizeGroup
        {
            Type = OrganizeGroupType.Kind,
            Kind = kind,
            Sort = kind == ItemKind.Materia ? OrganizeSort.Name : OrganizeSort.Category,
        }));
        return groups;
    }
}

/// <summary>An item together with the position at which it is displayed.</summary>
public sealed record PlacedItem(int Index, ItemStack Stack);

/// <param name="Sources">For every display position, the current position whose content should move there. Always a permutation.</param>
/// <param name="Groups">For every display position, the index of the group that claimed it, or -1.</param>
public sealed record Arrangement(int[] Sources, int[] Groups)
{
    public int MovedItems(IEnumerable<PlacedItem> items)
    {
        var occupied = items.Select(i => i.Index).ToHashSet();
        return this.Sources.Where((source, target) => source != target && occupied.Contains(source)).Count();
    }
}

public static class Organizer
{
    public const int PageSize = 35;
    public const int Columns = 5;

    /// <summary>The single role that can wear an item, or <see cref="JobRole.None"/> when several can.</summary>
    public static JobRole RoleOf(ItemDef def, IReadOnlyDictionary<uint, JobInfo> jobs)
    {
        var result = JobRole.None;
        foreach (var job in jobs.Values)
        {
            if (job.Role == JobRole.None || (def.JobMask & job.Mask) == 0)
                continue;
            if (result != JobRole.None && result != job.Role)
                return JobRole.None;
            result = job.Role;
        }

        return result;
    }

    public static Arrangement ArrangeInventory(
        IReadOnlyList<PlacedItem> items, int slotCount, OrganizeSettings settings, IReadOnlyDictionary<uint, JobInfo> jobs)
    {
        var groups = settings.Groups;
        var movable = items.Where(i => !settings.IgnoredPages.Contains(i.Index / PageSize)).ToList();
        var slots = Enumerable.Range(0, slotCount).Where(i => !settings.IgnoredPages.Contains(i / PageSize)).ToArray();

        var buckets = new List<(int Group, GroupStart Start, List<PlacedItem> Items)>();
        var assigned = movable.ToLookup(i => groups.FindIndex(g => g.Enabled && g.Accepts(i.Stack, jobs)));
        for (var g = 0; g < groups.Count; g++)
        {
            var bucket = assigned[g].ToList();
            if (bucket.Count == 0)
                continue;
            bucket.Sort(new ItemComparer(groups[g].Sort, groups[g].Descending, settings.PriorityJobs, jobs));
            buckets.Add((g, groups[g].Start, bucket));
        }

        // Anything no group wants goes last.
        var rest = assigned[-1].ToList();
        if (rest.Count > 0)
        {
            rest.Sort(new ItemComparer(OrganizeSort.Category, false, settings.PriorityJobs, jobs));
            buckets.Add((-1, GroupStart.Flow, rest));
        }

        // Row and page breaks cost space. When the bags are too full for them, give up on pages first, then on rows.
        var layout = TryLayout(buckets, slots, GroupStart.NewPage)
                     ?? TryLayout(buckets, slots, GroupStart.NewRow)
                     ?? TryLayout(buckets, slots, GroupStart.Flow)!;
        return Complete(layout, slotCount, settings.IgnoredPages);
    }

    public static Arrangement ArrangeArmoury(
        IReadOnlyList<PlacedItem> items, int slotCount, OrganizeSettings settings, IReadOnlyDictionary<uint, JobInfo> jobs)
    {
        var comparer = new ItemComparer(settings.ArmourySort, settings.ArmourySort == OrganizeSort.ItemLevel, settings.PriorityJobs, jobs);
        var sorted = items
            .OrderBy(i => settings.ArmouryGearsetsFirst && i.Stack.Gearsets.Count == 0 ? 1 : 0)
            .ThenBy(i => i, comparer)
            .ToList();
        var layout = sorted.Select((item, index) => (Target: index, item.Index, Group: 0)).ToList();
        return Complete(layout, slotCount, []);
    }

    /// <summary>Guards the write to game memory: every position must be used exactly once.</summary>
    public static bool IsPermutation(IReadOnlyList<int> sources)
    {
        var seen = new bool[sources.Count];
        foreach (var source in sources)
        {
            if (source < 0 || source >= seen.Length || seen[source])
                return false;
            seen[source] = true;
        }

        return true;
    }

    /// <summary>Finds two partial stacks of the same item that can be combined, smallest into largest.</summary>
    public static (ItemStack From, ItemStack To)? FindMerge(IEnumerable<ItemStack> stacks)
    {
        foreach (var group in stacks
                     .Where(s => s.Def.StackSize > 1 && s.Quantity < s.Def.StackSize && !s.IsCollectable)
                     .GroupBy(s => s.RuleKey))
        {
            var partial = group.OrderBy(s => s.Quantity).ThenByDescending(s => (s.Container, s.Slot)).ToList();
            if (partial.Count > 1)
                return (partial[0], partial[^1]);
        }

        return null;
    }

    private static List<(int Target, int Source, int Group)>? TryLayout(
        List<(int Group, GroupStart Start, List<PlacedItem> Items)> buckets, int[] slots, GroupStart strongestBreak)
    {
        var layout = new List<(int, int, int)>();
        var cursor = 0;
        foreach (var (group, start, items) in buckets)
        {
            var alignment = (GroupStart)Math.Min((int)start, (int)strongestBreak) switch
            {
                GroupStart.NewPage => PageSize,
                GroupStart.NewRow => Columns,
                _ => 1,
            };

            // Aligning only matters after something has been placed.
            while (cursor > 0 && cursor < slots.Length && slots[cursor] % alignment != 0)
                cursor++;

            foreach (var item in items)
            {
                if (cursor >= slots.Length)
                    return null;
                layout.Add((slots[cursor++], item.Index, group));
            }
        }

        return layout;
    }

    /// <summary>Extends a partial layout with the empty slots, keeping everything that has no reason to move in place.</summary>
    private static Arrangement Complete(List<(int Target, int Source, int Group)> layout, int slotCount, HashSet<int> ignoredPages)
    {
        var sources = Enumerable.Repeat(-1, slotCount).ToArray();
        var groups = Enumerable.Repeat(-1, slotCount).ToArray();
        var used = new bool[slotCount];

        foreach (var (target, source, group) in layout)
        {
            sources[target] = source;
            groups[target] = group;
            used[source] = true;
        }

        for (var i = 0; i < slotCount; i++)
        {
            if (sources[i] == -1 && !used[i])
            {
                sources[i] = i;
                used[i] = true;
            }
        }

        var leftovers = new Queue<int>(Enumerable.Range(0, slotCount).Where(i => !used[i]));
        for (var i = 0; i < slotCount; i++)
        {
            if (sources[i] == -1)
                sources[i] = leftovers.Dequeue();
        }

        return new Arrangement(sources, groups);
    }
}

public sealed class ItemComparer(
    OrganizeSort sort, bool descending, IReadOnlyList<uint> priorityJobs, IReadOnlyDictionary<uint, JobInfo> jobs) : IComparer<PlacedItem>
{
    private readonly Dictionary<ItemDef, (int Rank, int Role, int Job)> jobKeys = [];

    public int Compare(PlacedItem? x, PlacedItem? y)
    {
        if (x is null || y is null)
            return (x is null ? 0 : 1) - (y is null ? 0 : 1);

        var (a, b) = (x.Stack, y.Stack);
        var primary = sort switch
        {
            OrganizeSort.Gear => this.JobKey(a.Def).CompareTo(this.JobKey(b.Def)),
            OrganizeSort.Category => a.Def.UiCategoryOrder.CompareTo(b.Def.UiCategoryOrder),
            OrganizeSort.Name => CompareNames(a.Def.Name, b.Def.Name),
            OrganizeSort.ItemLevel => a.Def.ItemLevel.CompareTo(b.Def.ItemLevel),
            OrganizeSort.Quantity => a.Quantity.CompareTo(b.Quantity),
            _ => (a.VendorUnitPrice * a.Quantity).CompareTo(b.VendorUnitPrice * b.Quantity),
        };
        if (primary != 0)
            return descending ? -primary : primary;

        if (sort == OrganizeSort.Gear)
        {
            var gear = (a.Def.Slot ?? GearSlot.SoulCrystal).CompareTo(b.Def.Slot ?? GearSlot.SoulCrystal);
            if (gear == 0)
                gear = b.Def.ItemLevel.CompareTo(a.Def.ItemLevel);
            if (gear != 0)
                return gear;
        }

        var result = a.Def.UiCategoryOrder.CompareTo(b.Def.UiCategoryOrder);
        if (result == 0)
            result = CompareNames(a.Def.Name, b.Def.Name);
        if (result == 0)
            result = a.Def.Id.CompareTo(b.Def.Id);
        if (result == 0)
            result = b.IsHq.CompareTo(a.IsHq);
        if (result == 0)
            result = b.Quantity.CompareTo(a.Quantity);
        return result != 0 ? result : x.Index.CompareTo(y.Index);
    }

    /// <summary>Alphabetical, except that numbers and trailing roman numerals compare by value, so Materia IX sorts before X.</summary>
    public static int CompareNames(string x, string y)
    {
        var a = x.Split(' ');
        var b = y.Split(' ');
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            // Numbers sort before words, otherwise the order would not be transitive.
            var result = (ParseNumber(a[i]), ParseNumber(b[i])) switch
            {
                ({ } left, { } right) => left.CompareTo(right),
                (not null, null) => -1,
                (null, not null) => 1,
                _ => string.Compare(a[i], b[i], StringComparison.CurrentCultureIgnoreCase),
            };
            if (result != 0)
                return result;
        }

        return a.Length.CompareTo(b.Length);
    }

    private static int? ParseNumber(string word)
    {
        if (int.TryParse(word, out var number))
            return number;
        if (word.Length == 0)
            return null;

        var total = 0;
        var previous = 0;
        for (var i = word.Length - 1; i >= 0; i--)
        {
            var value = word[i] switch { 'I' => 1, 'V' => 5, 'X' => 10, 'L' => 50, _ => 0 };
            if (value == 0)
                return null;
            total += value < previous ? -value : value;
            previous = Math.Max(previous, value);
        }

        return total;
    }

    private (int Rank, int Role, int Job) JobKey(ItemDef def)
    {
        if (this.jobKeys.TryGetValue(def, out var key))
            return key;

        var role = Organizer.RoleOf(def, jobs);
        var rank = int.MaxValue;
        for (var i = 0; i < priorityJobs.Count; i++)
        {
            if (jobs.TryGetValue(priorityJobs[i], out var job) && (def.JobMask & job.Mask) != 0 && role == job.Role)
            {
                rank = i;
                break;
            }
        }

        // Gear shared by several jobs sorts by its most senior one, which keeps whole equipment series together.
        var first = jobs.Values
            .Where(j => j.Role != JobRole.None && (def.JobMask & j.Mask) != 0)
            .Select(j => j.Priority)
            .DefaultIfEmpty(int.MaxValue)
            .Min();
        key = (rank, role == JobRole.None ? int.MaxValue : (int)role, role == JobRole.None ? -BitOperations.PopCount(def.JobMask) : first);
        this.jobKeys[def] = key;
        return key;
    }
}
