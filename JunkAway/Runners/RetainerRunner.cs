using Dalamud.Game.Network.Structures;
using Dalamud.Plugin.Services;
using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.Runners;

/// <summary>Does something in a window of the open retainer, or of all retainers in turn.</summary>
internal abstract class RetainerRunner : Runner, IDisposable
{
    protected const string SalesWindow = "RetainerSellList";
    protected const string PriceWindow = "RetainerSell";

    // Commands understood by the price window.
    protected const int Confirm = 0;
    protected const int Cancel = 1;
    protected const int SetPrice = 2;
    protected const int SetQuantity = 3;
    private const int ComparePrices = 4;

    /// <summary>"Sell items in your inventory on the market." in the Addon sheet.</summary>
    private const uint SellFromInventoryText = 2380;

    private const int SearchAttempts = 2;

    /// <summary>The market board refuses searches that follow each other too quickly.</summary>
    private static readonly TimeSpan SearchCooldown = TimeSpan.FromSeconds(2);

    private readonly Dictionary<uint, List<LiveListing>> liveListings = [];
    private HashSet<ulong> ownRetainers = [];
    private DateTime lastSearch = DateTime.MinValue;
    private uint searchedItem;
    private DateTime lastOffering;

    protected RetainerRunner(IRunnerHost host, string title)
        : base(host, title) => Svc.MarketBoard.OfferingsReceived += this.OnOfferings;

    public override bool UsesRetainers => true;

    public void Dispose() => Svc.MarketBoard.OfferingsReceived -= this.OnOfferings;

    public override void CleanUp()
    {
        GameUi.Close("ItemSearchResult");
        GameUi.Send(PriceWindow, Cancel);
    }

    /// <summary>True as long as calling another retainer makes sense.</summary>
    protected abstract bool HasMoreWork { get; }

    protected abstract bool CanUse(int listings);

    protected abstract IEnumerable<float> WorkOnOpenRetainer();

    /// <summary>The entry of the retainer's menu that leads to the work, as a row of the Addon sheet.</summary>
    protected virtual uint MenuEntry => SellFromInventoryText;

    protected virtual bool IsWorkWindowOpen => GameUi.IsOpen(SalesWindow);

    protected virtual void CloseWorkWindow() => GameUi.Close(SalesWindow);

    protected IEnumerable<float> WorkOnRetainers()
    {
        this.ownRetainers = GameActions.ReadOwnRetainerIds();
        if (this.IsWorkWindowOpen)
        {
            foreach (var wait in this.WorkOnOpenRetainer())
                yield return wait;
        }
        else if (GameUi.IsOpen("RetainerList"))
        {
            foreach (var retainer in GameActions.ReadRetainers())
            {
                if (!this.HasMoreWork)
                    break;
                if (!this.CanUse(retainer.Listings))
                    continue;

                foreach (var wait in this.VisitRetainer(retainer.Index, retainer.Name))
                    yield return wait;
            }
        }
        else
        {
            throw new RunAbortedException("Open a summoning bell first");
        }
    }

    /// <summary>What the market board shows for an item, or null when it did not answer.</summary>
    protected IReadOnlyList<LiveListing>? LiveListingsOf(uint itemId) => this.liveListings.GetValueOrDefault(itemId);

    /// <summary>Asks the market board through the open price window.</summary>
    protected IEnumerable<float> LoadLiveListings(uint itemId)
    {
        for (var attempt = 0; attempt < SearchAttempts && !this.liveListings.ContainsKey(itemId); attempt++)
        {
            var cooldown = SearchCooldown - (DateTime.UtcNow - this.lastSearch);
            if (cooldown > TimeSpan.Zero)
                yield return (float)cooldown.TotalSeconds;

            this.searchedItem = itemId;
            this.lastSearch = DateTime.UtcNow;
            GameUi.Send(PriceWindow, ComparePrices);

            // Listings arrive in several packets, cheapest first.
            foreach (var wait in WaitFor(
                         () => this.liveListings.ContainsKey(itemId) && DateTime.UtcNow - this.lastOffering > TimeSpan.FromSeconds(0.6), 4))
                yield return wait;

            this.searchedItem = 0;
            GameUi.Close("ItemSearchResult");
            foreach (var wait in WaitFor(() => !GameUi.IsOpen("ItemSearchResult"), 2))
                yield return wait;
        }
    }

    protected static IEnumerable<float> CancelPriceWindow()
    {
        GameUi.Send(PriceWindow, Cancel);
        foreach (var wait in WaitFor(() => !GameUi.IsOpen(PriceWindow), 2))
            yield return wait;
    }

    /// <summary>Calls a retainer, does the work, and sends it away again.</summary>
    private IEnumerable<float> VisitRetainer(uint index, string name)
    {
        this.Status = $"Calling {name}";
        if (!GameUi.SelectRetainer(index))
            throw new RunAbortedException("The retainer list was closed");

        foreach (var wait in SkipDialogueUntil("SelectString", 15))
            yield return wait;
        yield return this.Pause;
        if (!GameUi.SelectMenuEntry(this.MenuEntry))
            throw new RunAbortedException($"{name} does not offer what is needed");

        foreach (var wait in WaitFor(() => this.IsWorkWindowOpen, 10))
            yield return wait;
        yield return this.Pause;

        foreach (var wait in this.WorkOnOpenRetainer())
            yield return wait;

        this.Status = $"Dismissing {name}";
        this.CloseWorkWindow();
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

    private void OnOfferings(IMarketBoardCurrentOfferings offerings)
    {
        if (this.searchedItem == 0)
            return;

        // An empty answer carries no item, but only one search is ever under way.
        if (offerings.ItemListings.Count == 0 || offerings.ItemListings[0].ItemId == this.searchedItem)
        {
            this.liveListings.TryAdd(this.searchedItem, []);
            this.lastOffering = DateTime.UtcNow;
        }

        foreach (var listing in offerings.ItemListings)
        {
            if (listing.ItemId != this.searchedItem)
                continue;

            var price = (int)Math.Min(listing.PricePerUnit, PriceAdvisor.MaxUnitPrice);
            this.liveListings[listing.ItemId].Add(
                new LiveListing(price, listing.IsHq, this.ownRetainers.Contains(listing.RetainerId), listing.OnMannequin));
        }
    }
}
