using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.Runners;

/// <summary>Throws items away for good.</summary>
internal sealed class DiscardRunner : Runner
{
    // "Discard <item>?" and its variant for collectables, in the Addon sheet.
    private const uint DiscardPrompt = 110;
    private const uint DiscardCollectablePrompt = 153;

    private readonly IReadOnlyList<Verdict> targets;
    private bool promptOpen;

    public DiscardRunner(IRunnerHost host, IReadOnlyList<Verdict> targets)
        : base(host, "Discarding")
    {
        // Whole stacks first, as they make the room that is needed to split others.
        this.targets = [.. targets.OrderBy(t => t.Reserved > 0)];
        this.Total = targets.Count;
    }

    public override CleanupAction? Action => CleanupAction.Discard;

    public override IEnumerable<float> Execute()
    {
        foreach (var target in this.targets)
        {
            var stack = target.Stack;
            this.Status = stack.Def.Name;

            if (this.Host.Revalidate(target, target.Quantity) is not { } verdict)
            {
                this.Skip(stack, "changed, unticked or protected since the run was planned");
                continue;
            }

            stack = verdict.Stack;
            if (this.Practice)
            {
                this.Succeed(stack, CleanupAction.Discard, target.Quantity, 0);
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

            // A prompt that is already open belongs to something else and must never be answered.
            if (GameUi.IsOpen("SelectYesno"))
                throw new RunAbortedException("Another prompt is waiting for your answer");

            this.promptOpen = true;
            GameActions.BeginDiscard(stack.Container, stack.Slot);
            foreach (var wait in WaitFor(() => GameUi.IsOpen("SelectYesno"), 3))
                yield return wait;

            var answer = GameUi.ConfirmPrompt(DiscardPrompt, DiscardCollectablePrompt);
            if (answer != YesNoResult.Confirmed)
            {
                GameUi.DeclinePrompt();
                this.promptOpen = false;
                this.Fail(stack, answer == YesNoResult.NotOpen ? "the discard prompt did not open" : "the prompt was not the expected one");
                yield return this.Pause;
                continue;
            }

            foreach (var wait in WaitFor(() => SlotChanged(stack), 4))
                yield return wait;
            this.promptOpen = false;

            if (SlotChanged(stack))
                this.Succeed(stack, CleanupAction.Discard, stack.Quantity, 0);
            else
                this.Fail(stack, "the game refused to discard it");
            yield return this.Pause;
        }
    }

    public override void CleanUp()
    {
        if (this.promptOpen)
            GameUi.DeclinePrompt();
    }
}
