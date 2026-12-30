using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.Runners;

/// <summary>Takes materia out of fully spiritbound gear, which then no longer has to be held back.</summary>
internal sealed class ExtractRunner : Runner
{
    private readonly IReadOnlyList<Verdict> targets;

    public ExtractRunner(IRunnerHost host, IReadOnlyList<Verdict> targets)
        : base(host, "Extracting materia")
    {
        this.targets = targets;
        this.Total = targets.Count;
    }

    public override CleanupAction? Action => CleanupAction.Extract;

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
                if (InventoryReader.FreeBagSlots().Count == 0)
                    throw new RunAbortedException("Your bags are too full for the materia");
            }

            if (this.Host.ReadSlot(stack.Container, stack.Slot) is not { CanExtract: true } current || !stack.IsSameAs(current))
            {
                this.Skip(stack, "it is no longer ready");
                continue;
            }

            if (this.Practice)
            {
                this.Succeed(stack, CleanupAction.Extract, 1, 0);
                yield return this.Pause;
                continue;
            }

            Extraction.Begin(stack.Container, stack.Slot);
            bool IsDone() => this.Host.ReadSlot(stack.Container, stack.Slot) is { Spiritbond: < ItemStack.FullSpiritbond };
            foreach (var wait in WaitFor(IsDone, 10))
                yield return wait;
            if (IsDone())
                this.Succeed(stack, CleanupAction.Extract, 1, 0);
            else
                this.Fail(stack, "the game did not extract it");
            yield return this.Pause;
        }
    }
}
