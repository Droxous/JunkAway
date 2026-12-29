namespace JunkAway.Core;

/// <param name="To">The stack to add to, or null to start a new one.</param>
public sealed record Transfer(ItemStack From, ItemStack? To, int Quantity)
{
    public bool IsWholeStack => this.Quantity == this.From.Quantity;
}

/// <summary>Finds items in the bags that a retainer or the saddlebag already holds some of.</summary>
public static class StoragePlanner
{
    /// <param name="bags">Everything in the bags, as amounts to keep count all of it.</param>
    /// <param name="stored">Contents of the storage that is currently open.</param>
    /// <param name="mayMove">False for stacks that have to stay where they are.</param>
    /// <param name="canStartStack">True when full stacks may be continued in a free slot.</param>
    public static Transfer? Next(
        IReadOnlyList<ItemStack> bags, IReadOnlyList<ItemStack> stored, ItemRules rules, Func<ItemStack, bool> mayMove, bool canStartStack)
    {
        foreach (var from in bags)
        {
            var def = from.Def;
            if (def.StackSize <= 1 || def.Unique || from.IsCollectable || rules.IsLocked(def.Id) || !mayMove(from))
                continue;

            var spare = bags.Where(s => s.Def.Id == def.Id).Sum(s => s.Quantity) - rules.AmountToKeep(def.Id);
            var allowed = Math.Min(from.Quantity, spare);
            if (allowed <= 0)
                continue;

            var matches = stored.Where(s => s.Def.Id == def.Id && s.IsHq == from.IsHq && !s.IsCollectable).ToList();
            if (matches.Where(s => s.Quantity < def.StackSize).MaxBy(s => s.Quantity) is { } target)
                return new Transfer(from, target, Math.Min(allowed, def.StackSize - target.Quantity));
            if (matches.Count > 0 && canStartStack)
                return new Transfer(from, null, allowed);
        }

        return null;
    }
}
