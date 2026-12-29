using Dalamud.Game.Network.Structures;
using Dalamud.Plugin.Services;
using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.Runners;

/// <summary>Lists items on the market, either through the open retainer or through all of them in turn.</summary>
internal sealed class MarketRunner : Runner, IDisposable
{
    /// <summary>"Sell items in your inventory on the market." in the Addon sheet.</summary>
    private const uint SellFromInventoryText = 2380;

    // Commands understood by the price window.
    private const int Confirm = 0;
    private const int Cancel = 1;
    private const int SetPrice = 2;
    private const int SetQuantity = 3;
    private const int ComparePrices = 4;

    /// <summary>The market board refuses searches that follow each other too quickly.</summary>
    private static readonly TimeSpan SearchCooldown = TimeSpan.FromSeconds(2);

    private readonly Queue<PlannedListing> queue;
    private readonly Dictionary<uint, List<LiveListing>> liveListings = [];
    private HashSet<ulong> ownRetainers = [];
    private DateTime lastSearch = DateTime.MinValue;
    private uint searchedItem;
    private DateTime lastOffering;

    public MarketRunner(IRunnerHost host, IReadOnlyList<PlannedListing> listings)
        : base(host, "Listing on the market")
    {
        this.queue = new Queue<PlannedListing>(listings);
        this.Total = listings.Count;
        Svc.MarketBoard.OfferingsReceived += this.OnOfferings;
    }

    public void Dispose() => Svc.MarketBoard.OfferingsReceived -= this.OnOfferings;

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

        this.ownRetainers = GameActions.ReadOwnRetainerIds();
        if (GameUi.IsOpen("RetainerSellList"))
        {
            foreach (var wait in this.ListOnOpenRetainer())
                yield return wait;
        }
        else if (GameUi.IsOpen("RetainerList"))
        {
            foreach (var retainer in GameActions.ReadRetainers())
            {
                if (this.queue.Count == 0)
                    break;
                if (retainer.Listings >= GameActions.RetainerMarketSlots)
                    continue;

                foreach (var wait in this.VisitRetainer(retainer.Index, retainer.Name))
                    yield return wait;
            }
        }
        else
        {
            throw new RunAbortedException("Open a summoning bell first");
        }

        if (this.queue.Count > 0)
            this.Status = $"No free market slots left for {this.queue.Count} listings";
    }

    public override void CleanUp()
    {
        GameUi.Close("ItemSearchResult");
        GameUi.Send("RetainerSell", Cancel);
    }

    private long NetOf(int unitPrice, int quantity) => PriceAdvisor.Net(unitPrice, quantity, this.Host.Config.Cleanup.Market);

    private IEnumerable<float> VisitRetainer(uint index, string name)
    {
        this.Status = $"Calling {name}";
        if (!GameUi.SelectRetainer(index))
            throw new RunAbortedException("The retainer list was closed");

        foreach (var wait in SkipDialogueUntil("SelectString", 15))
            yield return wait;
        yield return this.Pause;
        if (!GameUi.SelectMenuEntry(SellFromInventoryText))
            throw new RunAbortedException($"{name} does not offer to sell items from your inventory");

        foreach (var wait in WaitFor(() => GameUi.IsOpen("RetainerSellList"), 10))
            yield return wait;
        yield return this.Pause;

        foreach (var wait in this.ListOnOpenRetainer())
            yield return wait;

        this.Status = $"Dismissing {name}";
        GameUi.Close("RetainerSellList");
        foreach (var wait in WaitFor(() => GameUi.IsOpen("SelectString"), 10))
            yield return wait;
        yield return this.Pause;
        GameUi.Close("SelectString");
        foreach (var wait in SkipDialogueUntil("RetainerList", 15))
            yield return wait;
        yield return this.Pause;
    }

    private static IEnumerable<float> SkipDialogueUntil(string window, float timeout)
    {
        var end = DateTime.UtcNow.AddSeconds(timeout);
        while (!GameUi.IsOpen(window))
        {
            if (DateTime.UtcNow > end)
                throw new RunAbortedException("The retainer did not respond in time");
            GameUi.AdvanceDialogue();
            yield return 0.15f;
        }
    }

    private IEnumerable<float> ListOnOpenRetainer()
    {
        while (this.queue.Count > 0)
        {
            if (!GameUi.IsOpen("RetainerSellList"))
                throw new RunAbortedException("The retainer's sales window was closed");
            if (GameActions.UsedRetainerMarketSlots >= GameActions.RetainerMarketSlots)
                yield break;

            var planned = this.queue.Dequeue();
            this.Status = planned.Stack.Def.Name;
            if (this.Host.Revalidate(planned.Verdict) is not { } verdict || verdict.Stack.Quantity < planned.Quantity)
            {
                this.Skip(planned.Stack, "changed or protected since the run was planned");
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
        foreach (var wait in WaitFor(() => GameUi.IsOpen("RetainerSell"), 4))
            yield return wait;
        if (!GameUi.IsOpen("RetainerSell"))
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

            if (this.liveListings.TryGetValue(stack.Def.Id, out var live))
                price = PriceAdvisor.SuggestLive(stack, live, planned.Verdict.Quote, this.Host.Config.Cleanup.Market)?.UnitPrice ?? price;
        }

        if (ListingGuard.FindProblem(planned, price, this.Host.Config.Cleanup.Market) is { } problem)
        {
            GameUi.Send("RetainerSell", Cancel);
            this.Skip(stack, problem);
            foreach (var wait in WaitFor(() => !GameUi.IsOpen("RetainerSell"), 2))
                yield return wait;
            yield break;
        }

        GameUi.Send("RetainerSell", SetPrice, price);
        GameUi.Send("RetainerSell", SetQuantity, planned.Quantity);

        // Never confirm blindly: what the game is about to submit has to be exactly what was decided.
        bool Accepted() => GameActions.PendingListing == (stack.Container, stack.Slot, price, planned.Quantity);
        foreach (var wait in WaitFor(Accepted, 2))
            yield return wait;
        if (!Accepted())
        {
            var pending = GameActions.PendingListing;
            Svc.Log.Warning($"Wanted {(stack.Container, stack.Slot, price, planned.Quantity)}, but the game has {pending}");
            GameUi.Send("RetainerSell", Cancel);
            this.Fail(stack, "the game did not accept price and quantity");
            yield break;
        }

        yield return this.Pause;
        GameUi.Send("RetainerSell", Confirm);
        foreach (var wait in WaitFor(() => SlotChanged(stack), 5))
            yield return wait;

        if (SlotChanged(stack))
            this.Succeed(stack, CleanupAction.Market, planned.Quantity, this.NetOf(price, planned.Quantity));
        else
            this.Fail(stack, "the listing did not go through");
    }

    private IEnumerable<float> LoadLiveListings(uint itemId)
    {
        if (this.liveListings.ContainsKey(itemId))
            yield break;

        var cooldown = SearchCooldown - (DateTime.UtcNow - this.lastSearch);
        if (cooldown > TimeSpan.Zero)
            yield return (float)cooldown.TotalSeconds;

        this.searchedItem = itemId;
        this.lastSearch = DateTime.UtcNow;
        GameUi.Send("RetainerSell", ComparePrices);

        // Listings arrive in several packets, cheapest first.
        foreach (var wait in WaitFor(
                     () => this.liveListings.ContainsKey(itemId) && DateTime.UtcNow - this.lastOffering > TimeSpan.FromSeconds(0.6), 6))
            yield return wait;

        this.searchedItem = 0;
        GameUi.Close("ItemSearchResult");
        foreach (var wait in WaitFor(() => !GameUi.IsOpen("ItemSearchResult"), 2))
            yield return wait;
    }

    private void OnOfferings(IMarketBoardCurrentOfferings offerings)
    {
        foreach (var listing in offerings.ItemListings)
        {
            if (listing.ItemId != this.searchedItem || this.searchedItem == 0)
                continue;

            if (!this.liveListings.TryGetValue(listing.ItemId, out var list))
                this.liveListings[listing.ItemId] = list = [];
            var price = (int)Math.Min(listing.PricePerUnit, PriceAdvisor.MaxUnitPrice);
            list.Add(new LiveListing(price, listing.IsHq, this.ownRetainers.Contains(listing.RetainerId), listing.OnMannequin));
            this.lastOffering = DateTime.UtcNow;
        }
    }
}
