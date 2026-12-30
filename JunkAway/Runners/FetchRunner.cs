using FFXIVClientStructs.FFXIV.Client.Game;
using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.Runners;

/// <summary>Brings items that are not worth storing from the saddlebag or the retainers to the bags, where they can be cleaned up.</summary>
internal sealed class FetchRunner(IRunnerHost host) : RetainerRunner(host, "Fetching junk")
{
    /// <summary>Bag slots that stay free, so that the player can still pick something up.</summary>
    private const int SlotsToLeave = 5;

    private readonly bool useSaddlebag = StorageAccess.IsSaddlebagOpen && !StorageAccess.IsRetainerOpen;
    private const float PriceTimeout = 25;

    private bool bagsAreFull;
    private bool pricesAreMissing;

    /// <summary>Nothing leaves the player's possession.</summary>
    public override bool HonorsPracticeMode => false;

    public override bool UsesRetainers => !this.useSaddlebag;

    protected override bool HasMoreWork => !this.bagsAreFull;

    protected override Station Main => Storage(this.WorkOnOpenRetainer);

    protected override IEnumerable<Station> StationsFor(int listings) => [this.Main];

    public override string? Outcome => this switch
    {
        { bagsAreFull: true } => "Your bags are nearly full, clean up and fetch the rest afterwards",
        { pricesAreMissing: true } => "Some prices could not be loaded, so there may be more junk",
        { Total: 0 } => "No junk in there",
        _ => null,
    };

    public override IEnumerable<float> Execute() =>
        this.useSaddlebag ? this.Fetch(StorageAccess.Saddlebags, () => StorageAccess.IsSaddlebagOpen) : this.WorkOnRetainers();

    public override void CleanUp()
    {
    }

    public override IEnumerable<float> WorkOnOpenRetainer() => this.Fetch(StorageAccess.RetainerPages, () => StorageAccess.IsRetainerOpen);

    private IEnumerable<float> Fetch(IReadOnlyList<InventoryType> containers, Func<bool> isOpen)
    {
        foreach (var wait in WaitFor(() => StorageAccess.IsLoaded(containers), 5))
            yield return wait;
        if (!StorageAccess.IsLoaded(containers))
            throw new RunAbortedException("The contents could not be read");

        // Let the last of the contents arrive.
        yield return 0.5f;

        // Nothing counts as junk before its price is known, and nobody has asked for the price of what was never opened before.
        var marketable = this.Host.ReadContainers(containers).Where(s => s.Def.Marketable).Select(s => s.Def.Id).Distinct().ToList();
        this.Status = "Loading prices";
        foreach (var wait in WaitFor(() => !isOpen() || this.Host.HasQuotes(marketable), PriceTimeout))
            yield return wait;
        this.pricesAreMissing |= marketable.Any(id => this.Host.GetQuote(id) is null);

        var junk = this.Host.ReadJunk(containers);
        this.Total += junk.Count;
        foreach (var stack in junk)
        {
            if (!isOpen())
                throw new RunAbortedException("The storage was closed");

            var free = InventoryReader.FreeBagSlots();
            if (free.Count <= SlotsToLeave)
            {
                this.bagsAreFull = true;
                yield break;
            }

            this.Status = stack.Def.Name;
            if (!stack.IsSameAs(this.Host.ReadSlot(stack.Container, stack.Slot)))
            {
                this.Skip(stack, "it is no longer there");
                continue;
            }

            if (stack.Def.Unique && InventoryReader.CountOf(stack.Def.Id) > 0)
            {
                this.Skip(stack, "you can only carry one of these");
                continue;
            }

            if (this.useSaddlebag)
                GameActions.Move(stack.Container, stack.Slot, free[0].Container, free[0].Slot);
            else
                GameActions.RetrieveFromRetainer(stack.Container, stack.Slot);

            foreach (var wait in WaitFor(() => SlotChanged(stack), 4))
                yield return wait;
            if (SlotChanged(stack))
            {
                this.Done++;
                this.Note($"Fetched {stack.Def.Name} x{stack.Quantity}");
            }
            else
            {
                this.Fail(stack, "it could not be taken out");
            }

            yield return this.Pause;
        }
    }
}
