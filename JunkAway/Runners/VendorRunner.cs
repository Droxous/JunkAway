using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.Runners;

/// <summary>Sells items to whichever vendor or retainer is open.</summary>
internal sealed class VendorRunner : Runner
{
    private readonly IReadOnlyList<Verdict> targets;

    public VendorRunner(IRunnerHost host, IReadOnlyList<Verdict> targets)
        : base(host, "Selling to vendor")
    {
        // Whole stacks first, as they make the room that is needed to split others.
        this.targets = [.. targets.OrderBy(t => t.Reserved > 0)];
        this.Total = targets.Count;
    }

    public override CleanupAction? Action => CleanupAction.Vendor;

    public override IEnumerable<float> Execute()
    {
        foreach (var target in this.targets)
        {
            var stack = target.Stack;
            this.Status = stack.Def.Name;

            foreach (var wait in WaitFor(() => !GameActions.IsVendorBusy, 5))
                yield return wait;

            if (this.Host.Revalidate(target, target.Quantity) is not { } verdict)
            {
                this.Skip(stack, "changed, unticked or protected since the run was planned");
                continue;
            }

            stack = verdict.Stack;
            if (this.Practice)
            {
                this.Succeed(stack, CleanupAction.Vendor, target.Quantity, target.Value);
                yield return this.Pause;
                continue;
            }

            if (target.Reserved > 0)
            {
                if (InventoryReader.FreeBagSlots().Count == 0)
                {
                    this.Skip(stack, "a part of it stays, and splitting it needs a free bag slot");
                    continue;
                }

                ItemStack? part = null;
                foreach (var wait in this.SplitOff(stack, target.Quantity, p => part = p))
                    yield return wait;
                if (part is null || this.Host.Revalidate(verdict with { Stack = part }, part.Quantity) is not { } split)
                {
                    this.Fail(stack, "the part to keep could not be split off");
                    yield return this.Pause;
                    continue;
                }

                verdict = split;
                stack = split.Stack;
            }

            if (GameActions.VendorSource == VendorSource.None)
                throw new RunAbortedException("The vendor window was closed");
            if (GameUi.IsOpen("SelectYesno"))
                throw new RunAbortedException("Another prompt is waiting for your answer");

            var gilBefore = GameActions.Gil;
            var fromRetainer = GameActions.VendorSource == VendorSource.Retainer;
            GameActions.SellToVendor(stack.Container, stack.Slot);

            foreach (var wait in WaitFor(() => SlotChanged(stack) || GameUi.IsOpen("SelectYesno"), 4))
                yield return wait;

            // The game double-checks sales of rare or melded items. Those only get here when the player has decided so.
            if (!SlotChanged(stack) && GameActions.IsVendorAskingForConfirmation)
            {
                GameUi.ConfirmPrompt();
                foreach (var wait in WaitFor(() => SlotChanged(stack), 4))
                    yield return wait;
            }

            if (!SlotChanged(stack))
            {
                GameUi.DeclinePrompt();
                this.Fail(stack, "the vendor did not take it");
                yield return this.Pause;
                continue;
            }

            // Retainers keep the money themselves, so only shop sales show up in the player's purse.
            var earned = verdict.VendorTotal;
            if (!fromRetainer)
            {
                foreach (var wait in WaitFor(() => GameActions.Gil > gilBefore, 1))
                    yield return wait;
                if (GameActions.Gil > gilBefore)
                    earned = GameActions.Gil - gilBefore;
            }

            this.Succeed(stack, CleanupAction.Vendor, stack.Quantity, earned);
            yield return this.Pause;
        }
    }
}
