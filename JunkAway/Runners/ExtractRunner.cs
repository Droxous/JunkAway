using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.Runners;

/// <summary>Takes materia out of fully spiritbound gear, which then no longer has to be held back.</summary>
internal sealed class ExtractRunner : Runner
{
    private const string Menu = "ContextMenu";

    private readonly IReadOnlyList<Verdict> targets;
    private string problem = string.Empty;
    private bool hasStarted;
    private bool prefersMenu;
    private uint? openedWindow;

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

            var start = DateTime.UtcNow;
            foreach (var wait in this.Extract(stack))
                yield return wait;
            if (this.IsDone(stack))
                this.Succeed(stack, CleanupAction.Extract, 1, 0);
            else
                this.Fail(stack, this.problem, start);
            yield return this.Pause;
        }

        this.CleanUp();
    }

    public override void CleanUp()
    {
        if (this.openedWindow is { } container)
            Extraction.CloseWindow(container);
        this.openedWindow = null;
    }

    private bool IsDone(ItemStack stack) => this.Host.ReadSlot(stack.Container, stack.Slot) is { Spiritbond: < ItemStack.FullSpiritbond };

    /// <summary>Asks the game directly, and if it does not react, goes through the menu of the item like a player would.</summary>
    private IEnumerable<float> Extract(ItemStack stack)
    {
        this.problem = "the game did not extract it";
        if (!this.prefersMenu)
        {
            Extraction.Begin(stack.Container, stack.Slot);
            foreach (var wait in this.WaitForResult(stack))
                yield return wait;
            if (this.IsDone(stack) || this.hasStarted)
                yield break;

            this.Note($"{stack.Def.Name}: no reaction, trying the menu of the item");
        }

        if (!Extraction.IsWindowOpen(stack.Container))
        {
            // Bags and armoury chest each have their own window. Only one of them is needed at a time.
            this.CleanUp();
            Extraction.OpenWindow(stack.Container);
            this.openedWindow = stack.Container;
            foreach (var wait in WaitFor(() => Extraction.IsWindowOpen(stack.Container), 3))
                yield return wait;
            yield return this.Pause;
        }

        Extraction.OpenMenu(stack.Container, stack.Slot);
        foreach (var wait in WaitFor(() => GameUi.IsOpen(Menu), 3))
            yield return wait;
        if (!GameUi.IsOpen(Menu))
        {
            this.problem = "the menu of the item did not open";
            yield break;
        }

        yield return this.Pause;
        if (!stack.IsSameAs(this.Host.ReadSlot(stack.Container, stack.Slot)) || !Extraction.SelectInMenu())
        {
            GameUi.Close(Menu);
            this.problem = "the game does not offer to extract materia from it";
            yield break;
        }

        foreach (var wait in this.WaitForResult(stack))
            yield return wait;
        this.prefersMenu |= this.IsDone(stack);
    }

    /// <summary>Gives up early while nothing happens at all, but lets the game finish what it has started.</summary>
    private IEnumerable<float> WaitForResult(ItemStack stack)
    {
        this.hasStarted = false;
        var start = DateTime.UtcNow;
        while (!this.IsDone(stack) && DateTime.UtcNow < start.AddSeconds(this.hasStarted ? 10 : 4))
        {
            this.hasStarted |= Desynthesis.IsWorking;
            Extraction.Confirm();
            yield return 0.2f;
        }
    }
}
