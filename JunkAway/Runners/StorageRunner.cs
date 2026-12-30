using FFXIVClientStructs.FFXIV.Client.Game;
using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.Runners;

/// <summary>Moves items onto the stacks that a retainer or the saddlebag already has of them.</summary>
internal sealed class StorageRunner(IRunnerHost host, bool startStacks) : RetainerRunner(host, "Storing duplicates")
{
    /// <summary>"Entrust or withdraw items." in the Addon sheet.</summary>
    private const uint EntrustItemsText = 2378;

    /// <summary>Upper bound per storage, in case the game keeps refusing a move without an error.</summary>
    private const int MaxMoves = 280;

    private readonly bool useSaddlebag = StorageAccess.IsSaddlebagOpen && !StorageAccess.IsRetainerOpen;

    public override bool HonorsPracticeMode => false;

    public override bool UsesRetainers => !this.useSaddlebag;

    protected override bool HasMoreWork => true;

    protected override uint MenuEntry => EntrustItemsText;

    protected override bool IsWorkWindowOpen => StorageAccess.IsRetainerOpen;

    protected override void CloseWorkWindow() => StorageAccess.CloseRetainer();

    protected override bool CanUse(int listings) => true;

    public override IEnumerable<float> Execute()
    {
        foreach (var wait in this.useSaddlebag ? this.Store(StorageAccess.Saddlebags, () => StorageAccess.IsSaddlebagOpen) : this.WorkOnRetainers())
            yield return wait;
        this.Total = this.Done + this.Skipped;
        if (this.Total == 0)
            this.Outcome = "Nothing to store";
    }

    public override void CleanUp()
    {
        if (this.UsesRetainers)
            GameUi.Close("InputNumeric");
    }

    protected override IEnumerable<float> WorkOnOpenRetainer() => this.Store(StorageAccess.RetainerPages, () => StorageAccess.IsRetainerOpen);

    private IEnumerable<float> Store(IReadOnlyList<InventoryType> containers, Func<bool> isOpen)
    {
        foreach (var wait in WaitFor(() => StorageAccess.IsLoaded(containers), 5))
            yield return wait;
        if (!StorageAccess.IsLoaded(containers))
            throw new RunAbortedException("The contents could not be read");

        // Let the last of the contents arrive.
        yield return 0.5f;

        var refused = new HashSet<(uint, int)>();
        for (var i = 0; i < MaxMoves; i++)
        {
            if (!isOpen())
                throw new RunAbortedException("The storage was closed");

            var movable = this.Host.ReadStorableItems().Select(s => (s.Container, s.Slot)).Except(refused).ToHashSet();
            var free = InventoryReader.FreeSlots(containers);
            var transfer = StoragePlanner.Next(
                this.Host.ReadBags(), this.Host.ReadContainers(containers), this.Host.Config.Cleanup.Rules,
                s => movable.Contains((s.Container, s.Slot)), startStacks && free.Count > 0);
            if (transfer is null)
                yield break;

            var from = transfer.From;
            this.Status = from.Def.Name;
            if (this.useSaddlebag)
            {
                // Moving takes as much as fits. If more fits than may leave, that part has to become a stack of its own first.
                var room = transfer.To is { } to ? from.Def.StackSize - to.Quantity : from.Def.StackSize;
                if (Math.Min(room, from.Quantity) > transfer.Quantity)
                {
                    ItemStack? part = null;
                    foreach (var wait in this.SplitOff(from, transfer.Quantity, p => part = p))
                        yield return wait;
                    if (part is null)
                    {
                        refused.Add((from.Container, from.Slot));
                        this.Skip(from, "the stack could not be split");
                        continue;
                    }

                    from = part;
                }

                var (container, slot) = transfer.To is { } target ? (target.Container, target.Slot) : free[0];
                GameActions.Move(from.Container, from.Slot, container, slot);
            }
            else
            {
                GameActions.EntrustToRetainer(from.Container, from.Slot, askQuantity: !transfer.IsWholeStack);
                if (!transfer.IsWholeStack)
                {
                    foreach (var wait in WaitFor(() => GameUi.IsOpen("InputNumeric"), 3))
                        yield return wait;
                    yield return this.Pause;
                    GameUi.Send("InputNumeric", transfer.Quantity);
                }
            }

            foreach (var wait in WaitFor(() => SlotChanged(from), 4))
                yield return wait;
            if (SlotChanged(from))
            {
                this.Done++;
                this.Total = this.Done;
            }
            else
            {
                GameUi.Close("InputNumeric");
                refused.Add((from.Container, from.Slot));
                this.Fail(from, "the storage did not take it");
            }

            yield return this.Pause;
        }
    }
}
