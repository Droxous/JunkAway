using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.Runners;

/// <summary>Lists items on the market, filling up one retainer after the other.</summary>
internal sealed class MarketRunner : RetainerRunner
{
    private readonly Queue<PlannedListing> queue;

    public MarketRunner(IRunnerHost host, IReadOnlyList<PlannedListing> listings)
        : base(host, "Listing on the market")
    {
        this.queue = new Queue<PlannedListing>(listings);
        this.Total = listings.Count;
    }

    protected override bool HasMoreWork => this.queue.Count > 0;

    public override CleanupAction? Action => CleanupAction.Market;

    protected override Station Main => Sales(this.WorkOnOpenRetainer);

    protected override IEnumerable<Station> StationsFor(int listings) => this.CanUse(listings) ? [this.Main] : [];

    public bool CanUse(int listings) => this.queue.Count > 0 && listings < GameActions.RetainerMarketSlots;

    public override IEnumerable<float> Execute()
    {
        if (this.Practice)
        {
            foreach (var listing in this.queue)
            {
                this.Status = listing.Stack.Def.Name;
                this.Succeed(listing.Stack, CleanupAction.Market, listing.Quantity, this.NetOf(listing.UnitPrice, listing.Quantity));
                yield return this.Pause;
            }

            yield break;
        }

        foreach (var wait in this.WorkOnRetainers())
            yield return wait;
    }

    public override string? Outcome => this.Practice || this.queue.Count == 0
        ? null
        : $"No free market slots left for {this.queue.Count} {(this.queue.Count == 1 ? "listing" : "listings")}";

    private long NetOf(int unitPrice, int quantity) => PriceAdvisor.Net(unitPrice, quantity, this.Host.Config.Cleanup.Market);

    public override IEnumerable<float> WorkOnOpenRetainer()
    {
        while (this.queue.Count > 0)
        {
            if (!GameUi.IsOpen(SalesWindow))
                throw new RunAbortedException("The retainer's sales window was closed");
            if (GameActions.UsedRetainerMarketSlots >= GameActions.RetainerMarketSlots)
                yield break;

            var planned = this.queue.Dequeue();
            this.Status = planned.Stack.Def.Name;
            if (this.Host.Revalidate(planned.Verdict, planned.Quantity) is not { } verdict || verdict.Stack.Quantity < planned.Quantity)
            {
                this.Skip(planned.Stack, "changed, unticked or protected since the run was planned");
                continue;
            }

            foreach (var wait in this.ListItem(planned, verdict.Stack))
                yield return wait;
            yield return this.Pause;
        }
    }

    private IEnumerable<float> ListItem(PlannedListing planned, ItemStack stack)
    {
        GameActions.BeginListing(stack.Container, stack.Slot);
        foreach (var wait in WaitFor(() => GameUi.IsOpen(PriceWindow), 4))
            yield return wait;
        if (!GameUi.IsOpen(PriceWindow))
        {
            this.Fail(stack, "the price window did not open");
            yield break;
        }

        yield return this.Pause;

        var price = planned.UnitPrice;
        if (this.Host.Config.VerifyLivePrices)
        {
            foreach (var wait in this.LoadLiveListings(stack.Def.Id))
                yield return wait;

            if (this.LiveListingsOf(stack.Def.Id) is { } live)
                price = PriceAdvisor.SuggestLive(stack, live, planned.Verdict.Quote, this.Host.Config.Cleanup.Market)?.UnitPrice ?? price;
        }

        // Better to wait for a buyer at the player's minimum than not to list at all.
        price = Math.Max(price, planned.Verdict.Rule?.MinUnitPrice ?? 0);
        if (ListingGuard.FindProblem(planned, price, this.Host.Config.Cleanup.Market) is { } problem)
        {
            this.Skip(stack, problem);
            foreach (var wait in CancelPriceWindow())
                yield return wait;
            yield break;
        }

        GameUi.Send(PriceWindow, SetPrice, price);
        GameUi.Send(PriceWindow, SetQuantity, planned.Quantity);

        // Never confirm blindly: what the game is about to submit has to be exactly what was decided.
        bool Accepted() => GameActions.PendingListing == (stack.Container, stack.Slot, price, planned.Quantity);
        foreach (var wait in WaitFor(Accepted, 2))
            yield return wait;
        if (!Accepted())
        {
            var pending = GameActions.PendingListing;
            this.Note($"Wanted {(stack.Container, stack.Slot, price, planned.Quantity)}, but the game has {pending}");
            foreach (var wait in CancelPriceWindow())
                yield return wait;
            this.Fail(stack, "the game did not accept price and quantity");
            yield break;
        }

        yield return this.Pause;
        GameUi.Send(PriceWindow, Confirm);
        foreach (var wait in WaitFor(() => SlotChanged(stack), 5))
            yield return wait;

        if (SlotChanged(stack))
            this.Succeed(stack, CleanupAction.Market, planned.Quantity, this.NetOf(price, planned.Quantity));
        else
            this.Fail(stack, "the listing did not go through");
    }
}
