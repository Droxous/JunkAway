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

    /// <summary>After that many searches in a row without an answer, the retainer keeps its prices.</summary>
    private const int MostUnanswered = 2;

    private int unchanged;
    private int unanswered;

    public override bool ActsInPractice => true;

    protected override Station Main => Sales(this.WorkOnOpenRetainer);

    protected override IEnumerable<Station> StationsFor(int listings) => listings > 0 ? [this.Main] : [];

    public override IEnumerable<float> Execute() => this.WorkOnRetainers();

    public override string? Outcome => this.unchanged switch
    {
        0 => null,
        1 => "1 price was fine already",
        _ => $"{this.unchanged} prices were fine already",
    };

    public override IEnumerable<float> WorkOnOpenRetainer()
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

        this.unanswered = 0;
        foreach (var stack in stacks)
        {
            // The next retainer gets another chance, and everything else in a round goes on.
            if (this.unanswered >= MostUnanswered)
            {
                this.Skip(stack, "the market board does not answer at the moment");
                continue;
            }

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

        // The window and the market board take seconds, so only open them when the price can change.
        var cleanup = this.Host.Config.Cleanup;
        var rule = cleanup.Rules.IsLocked(stack) ? new ItemRule { Action = RuleAction.Lock } : cleanup.Rules.Find(stack.Def.Id, stack.IsHq);
        if (Repricer.WhyKeep(stack, this.Host.GetQuote(stack.Def.Id), rule) is { } reason)
        {
            this.Note($"Kept {stack.Def.Name} at {current:N0}: {reason}");
            this.unchanged++;
            this.Done++;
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
            this.Note($"Wanted to adjust {(stack.Container, stack.Slot)}, but the game has {GameActions.PendingListing}");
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
            this.unanswered++;
            this.Skip(stack, "the market board did not answer");
            yield break;
        }

        this.unanswered = 0;

        var decision = Repricer.Decide(stack, current, live, this.Host.GetQuote(stack.Def.Id), rule, cleanup.Market);
        if (decision.NewPrice is not { } price)
        {
            this.Note($"Kept {stack.Def.Name} at {current:N0}: {decision.Reason}");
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
