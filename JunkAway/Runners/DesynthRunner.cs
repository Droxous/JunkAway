using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.Runners;

/// <summary>Breaks gear down for materials, one piece after the other.</summary>
internal sealed class DesynthRunner : Runner
{
    private readonly IReadOnlyList<Verdict> targets;

    public DesynthRunner(IRunnerHost host, IReadOnlyList<Verdict> targets)
        : base(host, "Desynthesizing")
    {
        this.targets = targets;
        this.Total = targets.Count;
    }

    public override CleanupAction? Action => CleanupAction.Desynth;

    public override IEnumerable<float> Execute()
    {
        foreach (var target in this.targets)
        {
            var stack = target.Stack;
            this.Status = stack.Def.Name;

            if (!this.Practice)
            {
                foreach (var wait in WaitFor(() => !Desynthesis.IsWorking, 6))
                    yield return wait;
                if (Desynthesis.IsBlocked)
                    throw new RunAbortedException("Your character is busy");
                if (InventoryReader.FreeBagSlots().Count < Desynthesis.BagSlotsNeeded)
                    throw new RunAbortedException("Your bags are too full for the materials");
            }

            if (this.Host.Revalidate(target, 1) is null)
            {
                this.Skip(stack, "changed, unticked or protected since the run was planned");
                continue;
            }

            if (this.Practice)
            {
                this.Succeed(stack, CleanupAction.Desynth, 1, 0);
                yield return this.Pause;
                continue;
            }

            // Never confirm blindly: the game has to be about to take apart exactly this slot.
            Desynthesis.Begin(stack.Container, stack.Slot);
            bool IsRightItem() => Desynthesis.Pending == (stack.Container, stack.Slot);
            foreach (var wait in WaitFor(() => GameUi.IsOpen("SalvageDialog") && IsRightItem(), 3))
                yield return wait;
            if (!GameUi.IsOpen("SalvageDialog") || !IsRightItem())
            {
                this.Note($"Wanted to desynthesize {(stack.Container, stack.Slot)}, but the game has {Desynthesis.Pending}");
                Desynthesis.CloseWindows();
                this.Fail(stack, "the desynthesis window did not open for it");
                yield return this.Pause;
                continue;
            }

            var before = InventoryReader.CountAll();
            yield return this.Pause;
            if (!IsRightItem())
                throw new RunAbortedException("Another item was picked in the meantime");

            Desynthesis.Confirm();
            foreach (var wait in WaitFor(() => SlotChanged(stack), 10))
                yield return wait;
            var succeeded = SlotChanged(stack);
            if (succeeded)
                this.Succeed(stack, CleanupAction.Desynth, 1, 0);
            else
                this.Fail(stack, "the game did not desynthesize it");

            // The character may stay occupied for as long as the result is on screen.
            var end = DateTime.UtcNow.AddSeconds(6);
            do
            {
                yield return this.Pause;
                Desynthesis.CloseWindows();
            }
            while (Desynthesis.IsWorking && DateTime.UtcNow < end);

            if (!succeeded)
                continue;

            // Whatever is new in the bags came out of it.
            var results = InventoryReader.CountAll()
                .Select(e => (ItemId: e.Key, Quantity: e.Value - before.GetValueOrDefault(e.Key)))
                .Where(e => e.Quantity > 0)
                .ToList();
            this.Host.LearnDesynthesis(stack.Def, results);
            this.Note($"Results: {string.Join(", ", results.Select(r => $"{this.Host.FindItem(r.ItemId)?.Name} x{r.Quantity}"))}");
        }
    }

    public override void CleanUp()
    {
        if (!this.Practice)
            Desynthesis.CloseWindows();
    }
}
