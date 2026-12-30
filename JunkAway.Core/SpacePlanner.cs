namespace JunkAway.Core;

public enum SpaceStepKind
{
    /// <summary>Combine partial stacks.</summary>
    Merge,

    /// <summary>Move loose gear to the armoury chest.</summary>
    Stow,

    /// <summary>Do what the clean-up page suggests.</summary>
    CleanUp,

    /// <summary>Add to stacks that a retainer or the saddlebag already has.</summary>
    Store,

    /// <summary>Things without any protection that the player could do without.</summary>
    Consider,
}

/// <param name="Slots">Bag slots that become free.</param>
/// <param name="Action">Only for <see cref="SpaceStepKind.CleanUp"/>.</param>
public sealed record SpaceStep(SpaceStepKind Kind, int Slots, IReadOnlyList<Verdict> Items, CleanupAction? Action = null);

/// <param name="Steps">From the least painful to the most.</param>
public sealed record SpacePlan(int Wanted, IReadOnlyList<SpaceStep> Steps)
{
    public int Slots => this.Steps.Sum(s => s.Slots);

    public bool IsEnough => this.Slots >= this.Wanted;
}

/// <summary>Contents of the saddlebag or of one retainer, as last seen.</summary>
public sealed record StorageView(string Name, int Size, bool IsOpen, IReadOnlyList<Verdict> Items)
{
    public int Free => this.Size - this.Items.Count;

    /// <summary>What the player would clean up if it were in the bags.</summary>
    public IEnumerable<Verdict> Junk => this.Items.Where(v => v.Action != CleanupAction.Keep);
}

public static class SpacePlanner
{
    /// <summary>Free slots that every section of the armoury chest keeps. In a full one, there is no room to change jobs.</summary>
    public const int ArmouryReserve = 3;

    /// <param name="verdicts">Items in the bags. Others are ignored.</param>
    /// <param name="armouryFree">Free armoury chest slots by gear slot.</param>
    /// <param name="mayMove">False for stacks on pages that the player wants left alone. They can still be sold.</param>
    public static SpacePlan Plan(
        int wanted, IReadOnlyList<Verdict> verdicts, IReadOnlyDictionary<GearSlot, int> armouryFree, IReadOnlyList<StorageView> storages,
        ItemRules rules, bool startStacks, Func<Verdict, bool> isSelected, Func<ItemStack, bool> mayMove)
    {
        var steps = new List<SpaceStep>();
        var left = verdicts.Where(v => v.Stack.Area == BagArea.Inventory).ToList();
        List<Verdict> Movable() => left.Where(v => mayMove(v.Stack)).ToList();
        void Add(SpaceStepKind kind, List<Verdict> items, CleanupAction? action = null)
        {
            if (items.Count == 0 || steps.Sum(s => s.Slots) >= wanted)
                return;
            steps.Add(new SpaceStep(kind, items.Count, items, action));
            left = left.Except(items, ReferenceEqualityComparer.Instance).Cast<Verdict>().ToList();
        }

        Add(SpaceStepKind.Merge, Mergeable(Movable()));
        Add(SpaceStepKind.Stow, Stowable(Movable(), armouryFree));

        // Seals and gil first, what cannot be recovered last.
        foreach (var action in new[] { CleanupAction.Vendor, CleanupAction.Deliver, CleanupAction.Market, CleanupAction.Desynth, CleanupAction.Discard })
            Add(SpaceStepKind.CleanUp, left.Where(v => v.Action == action && v.Reserved == 0 && isSelected(v)).ToList(), action);

        Add(SpaceStepKind.Store, Storable(Movable(), storages, rules, startStacks));

        var missing = wanted - steps.Sum(s => s.Slots);
        Add(SpaceStepKind.Consider, left
            .Where(v => v is { Action: CleanupAction.Keep, Protections.Count: 0, Rule: null } && rules.AmountToKeep(v.Stack.Def.Id) == 0)
            .OrderBy(v => Math.Max(v.VendorTotal, v.MarketTotal ?? 0))
            .Take(Math.Max(0, missing))
            .ToList());
        return new SpacePlan(wanted, steps);
    }

    /// <summary>The stacks that disappear when everything is combined.</summary>
    private static List<Verdict> Mergeable(List<Verdict> verdicts) => verdicts
        .Where(v => v.Stack.Def.StackSize > 1 && !v.Stack.IsCollectable)
        .GroupBy(v => v.Stack.RuleKey)
        .SelectMany(group =>
        {
            var size = group.First().Stack.Def.StackSize;
            var needed = (group.Sum(v => v.Stack.Quantity) + size - 1) / size;
            return group.OrderBy(v => v.Stack.Quantity).Take(group.Count() - needed);
        })
        .ToList();

    private static List<Verdict> Stowable(List<Verdict> verdicts, IReadOnlyDictionary<GearSlot, int> free)
    {
        // What is about to go does not have to be stowed first.
        return verdicts
            .Where(v => v.Action == CleanupAction.Keep && v.Stack.Def.Slot is not null)
            .GroupBy(v => v.Stack.Def.Slot!.Value)
            .SelectMany(group => group.Take(Math.Max(0, free.GetValueOrDefault(group.Key) - ArmouryReserve)))
            .ToList();
    }

    private static List<Verdict> Storable(List<Verdict> verdicts, IReadOnlyList<StorageView> storages, ItemRules rules, bool startStacks)
    {
        // Room in the existing stacks of every storage, and what is needed to start new ones.
        var room = storages
            .SelectMany((storage, index) => storage.Items.Select(v => (Storage: index, v.Stack)))
            .Where(s => s.Stack.Def.StackSize > 1 && !s.Stack.IsCollectable)
            .GroupBy(s => (s.Storage, s.Stack.RuleKey))
            .ToDictionary(g => g.Key, g => g.Sum(s => s.Stack.Def.StackSize - s.Stack.Quantity));
        var free = storages.Select(s => s.Free).ToArray();

        var result = new List<Verdict>();
        foreach (var verdict in verdicts)
        {
            var stack = verdict.Stack;
            if (verdict.Action != CleanupAction.Keep || stack.Def.StackSize <= 1 || stack.Def.Unique || stack.IsCollectable
                || rules.IsLocked(stack) || rules.AmountToKeep(stack.Def.Id) > 0)
                continue;

            for (var i = 0; i < storages.Count; i++)
            {
                if (!room.TryGetValue((i, stack.RuleKey), out var available))
                    continue;
                if (available < stack.Quantity)
                {
                    if (!startStacks || free[i] == 0)
                        continue;
                    free[i]--;
                    available += stack.Def.StackSize;
                }

                room[(i, stack.RuleKey)] = available - stack.Quantity;
                result.Add(verdict);
                break;
            }
        }

        return result;
    }
}
