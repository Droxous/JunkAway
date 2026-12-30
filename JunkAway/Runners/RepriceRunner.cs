using FFXIVClientStructs.FFXIV.Client.Game;
using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.Runners;

/// <summary>
/// Compares everything the retainers already have for sale with current listings and adjusts the prices.
/// In practice mode it looks at the same windows, but cancels instead of confirming.
/// </summary>
internal sealed class RepriceRunner(IRunnerHost host) : RetainerRunner(host, "Updating prices")
{
    private const float PriceTimeout = 25;

    private int unchanged;

    public override bool ActsInPractice => true;

    protected override bool HasMoreWork => true;

    protected override bool CanUse(int listings) => listings > 0;

    public override IEnumerable<float> Execute()
    {
        foreach (var wait in this.WorkOnRetainers())
            yield return wait;
        if (this.unchanged > 0)
            this.Outcome = this.unchanged == 1 ? "1 price was fine already" : $"{this.unchanged} prices were fine already";
    }

    protected override IEnumerable<float> WorkOnOpenRetainer()
    {
        // The contents arrive a moment after the window does.
        foreach (var wait in WaitFor(() => GameActions.ReadSalesList().Count > 0, 3))
            yield return wait;

        var slots = GameActions.ReadSalesList();
        this.Total += slots.Count;

        var stacks = slots.Select(slot => this.Host.ReadSlot((uint)InventoryType.RetainerMarket, slot)).OfType<ItemStack>().ToList();
        this.Status = "Loading past sales";
        foreach (var wait in WaitFor(() => this.Host.HasQuotes(stacks.Select(s => s.Def.Id)), PriceTimeout))
            yield return wait;

        foreach (var stack in stacks)
        {
            if (!GameUi.IsOpen(SalesWindow))
                throw new RunAbortedException("The retainer's sales window was closed");

            this.Status = stack.Def.Name;
            foreach (var wait in this.Reprice(stack))
                yield return wait;
            yield return this.Pause;
        }
    }

    private IEnumerable<float> Reprice(ItemStack stack)
    {
        var current = GameActions.RetainerMarketPrice(stack.Slot);
        var index = GameActions.ReadSalesList().IndexOf(stack.Slot);
        if (index < 0 || current <= 0)
        {
            this.Skip(stack, "it is no longer for sale");
            yield break;
        }

        GameUi.OpenSalesListMenu(index);
        foreach (var wait in WaitFor(() => GameUi.IsOpen("ContextMenu"), 3))
            yield return wait;
        yield return this.Pause;
        if (!GameUi.SelectAdjustPrice())
        {
            // Items on a mannequin show up in the list, but their price is set elsewhere.
            GameUi.Close("ContextMenu");
            this.Skip(stack, "its price cannot be adjusted here");
            yield break;
        }

        foreach (var wait in WaitFor(() => GameUi.IsOpen(PriceWindow), 4))
            yield return wait;
        yield return this.Pause;

        bool IsRightItem() => GameActions.PendingListing is var p && p.Container == stack.Container && p.Slot == stack.Slot;
        if (!GameUi.IsOpen(PriceWindow) || !IsRightItem())
        {
            Svc.Log.Warning($"Wanted to adjust {(stack.Container, stack.Slot)}, but the game has {GameActions.PendingListing}");
            foreach (var wait in CancelPriceWindow())
                yield return wait;
            this.Fail(stack, "the price window did not open for it");
            yield break;
        }

        foreach (var wait in this.LoadLiveListings(stack.Def.Id))
            yield return wait;
        if (this.LiveListingsOf(stack.Def.Id) is not { } live)
        {
            foreach (var wait in CancelPriceWindow())
                yield return wait;
            this.Fail(stack, "the market board did not answer");
            yield break;
        }

        var cleanup = this.Host.Config.Cleanup;
        var decision = Repricer.Decide(stack, current, live, this.Host.GetQuote(stack.Def.Id), cleanup.Rules.Find(stack.Def.Id, stack.IsHq), cleanup.Market);
        if (decision.NewPrice is not { } price)
        {
            Svc.Log.Information($"Kept {stack.Def.Name} at {current:N0}: {decision.Reason}");
            this.unchanged++;
            this.Done++;
            foreach (var wait in CancelPriceWindow())
                yield return wait;
            yield break;
        }

        if (this.Practice)
        {
            foreach (var wait in CancelPriceWindow())
                yield return wait;
            this.RecordPriceChange(stack, current, price);
            yield break;
        }

        GameUi.Send(PriceWindow, SetPrice, price);
        bool Accepted() => IsRightItem() && GameActions.PendingListing.UnitPrice == price && GameActions.PendingListing.Quantity == stack.Quantity;
        foreach (var wait in WaitFor(Accepted, 2))
            yield return wait;
        if (!Accepted())
        {
            foreach (var wait in CancelPriceWindow())
                yield return wait;
            this.Fail(stack, "the game did not accept the price");
            yield break;
        }

        yield return this.Pause;
        GameUi.Send(PriceWindow, Confirm);
        foreach (var wait in WaitFor(() => GameActions.RetainerMarketPrice(stack.Slot) == price, 5))
            yield return wait;

        if (GameActions.RetainerMarketPrice(stack.Slot) == price)
            this.RecordPriceChange(stack, current, price);
        else
            this.Fail(stack, "the new price did not go through");
    }
}
