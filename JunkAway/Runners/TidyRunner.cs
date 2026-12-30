using FFXIVClientStructs.FFXIV.Client.Game;
using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.Runners;

/// <summary>Combines partial stacks, optionally moves loose gear to the armoury chest, then applies the configured order.</summary>
internal sealed class TidyRunner(IRunnerHost host, bool mergeStacks, bool stowGear, bool arrange = true) : Runner(host, arrange ? "Organizing" : "Making room")
{
    /// <summary>Upper bound for a full inventory, in case the game keeps refusing a move without an error.</summary>
    private const int MaxMoves = 280;

    public override bool HonorsPracticeMode => false;

    public override IEnumerable<float> Execute()
    {
        var refused = new HashSet<(uint, int)>();
        for (var i = 0; i < MaxMoves; i++)
        {
            var bags = this.Host.ReadMovableItems()
                .Where(s => s.Area == BagArea.Inventory && !refused.Contains((s.Container, s.Slot)))
                .ToList();
            if (FindMove(bags, mergeStacks, stowGear ? this.Stowable(bags) : []) is not { } move)
                break;

            this.Status = move.Stack.Def.Name;
            GameActions.Move(move.Stack.Container, move.Stack.Slot, (uint)move.Container, move.Slot);
            foreach (var wait in WaitFor(() => SlotChanged(move.Stack), 3))
                yield return wait;

            if (SlotChanged(move.Stack))
            {
                this.Done++;
                this.Host.FollowMove(move.Stack, (uint)move.Container, move.Slot);
            }
            else
            {
                refused.Add((move.Stack.Container, move.Stack.Slot));
            }

            yield return this.Pause;
        }

        if (arrange)
        {
            this.Status = "Sorting";
            this.Done += this.Host.ApplyOrder();
        }

        this.Total = this.Done;
    }

    /// <summary>When it is about room, gear that is on its way out must not take the free slots of the armoury chest.</summary>
    private List<ItemStack> Stowable(List<ItemStack> bags)
    {
        if (arrange)
            return bags;

        var kept = this.Host.ReadStorableItems().Select(s => (s.Container, s.Slot)).ToHashSet();
        return bags.Where(s => kept.Contains((s.Container, s.Slot))).ToList();
    }

    private static (ItemStack Stack, InventoryType Container, int Slot)? FindMove(List<ItemStack> bags, bool merge, List<ItemStack> stowable)
    {
        if (merge && Organizer.FindMerge(bags) is { } pair)
            return (pair.From, (InventoryType)pair.To.Container, pair.To.Slot);

        foreach (var stack in stowable)
        {
            if (stack.Def.Slot is not { } slot || InventoryReader.ArmourySectionOf(slot) is not { } section)
                continue;

            var size = InventoryReader.SizeOf(section);
            for (var free = 0; free < size; free++)
            {
                if (InventoryReader.Peek((uint)section, free).ItemId == 0)
                    return (stack, section, free);
            }
        }

        return null;
    }
}
