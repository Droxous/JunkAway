using FFXIVClientStructs.FFXIV.Client.Game;
using JunkAway.Core;
using JunkAway.Game;
using JunkAway.Services;

namespace JunkAway.Runners;

/// <summary>Stops a run and tells the player why.</summary>
internal sealed class RunAbortedException(string message) : Exception(message);

/// <summary>
/// A sequence of game actions spread over many frames. Steps yield the seconds to wait before they want to continue.
/// </summary>
internal abstract class Runner(IRunnerHost host, string title)
{
    private const float PollInterval = 0.05f;
    private const int MaxFailuresInARow = 3;

    /// <summary>More than enough to see what happened, without growing forever.</summary>
    private const int MaxLogLines = 400;

    private readonly Random random = new();
    private readonly List<string> log = [];
    private int failuresInARow;

    protected IRunnerHost Host { get; } = host;

    public string Title { get; } = title;

    /// <summary>What the run does to items. Null when it does several things, or nothing that could go wrong.</summary>
    public virtual CleanupAction? Action => null;

    /// <summary>What happened so far, line by line.</summary>
    public virtual IReadOnlyList<string> Log => this.log;

    public virtual string Status { get; protected set; } = "Starting";

    /// <summary>Anything worth telling once the run is through.</summary>
    public virtual string? Outcome { get; protected set; }

    public virtual int Total { get; protected set; }

    public virtual int Done { get; protected set; }

    public virtual int Skipped { get; protected set; }

    /// <summary>Gil earned so far. For market listings this is the expected payout.</summary>
    public virtual long Gil { get; protected set; }

    /// <summary>Company seals earned so far.</summary>
    public long Seals { get; protected set; }

    /// <summary>True for runs that open game windows even in practice mode, without confirming anything.</summary>
    public virtual bool ActsInPractice => false;

    /// <summary>True for runs that other retainer plugins must not interfere with.</summary>
    public virtual bool UsesRetainers => false;

    public abstract IEnumerable<float> Execute();

    /// <summary>Puts the game back into a sensible state after a run ended early.</summary>
    public virtual void CleanUp()
    {
    }

    /// <summary>Fixed when the run starts, so that flipping the switch cannot turn a rehearsal into the real thing.</summary>
    public bool Practice { get; } = host.Config.PracticeMode;

    /// <summary>False for runs that work the same in practice mode, as they cannot lose anything.</summary>
    public virtual bool HonorsPracticeMode => true;

    protected float Pause
    {
        get
        {
            var delay = Math.Max(Configuration.MinimumActionDelay, this.Host.Config.ActionDelay);
            return delay * (1f + (this.random.NextSingle() * 0.4f)) / 1000f;
        }
    }

    /// <summary>Waits until the condition holds or time is up. Callers check the condition again afterwards.</summary>
    protected static IEnumerable<float> WaitFor(Func<bool> condition, float timeout)
    {
        var end = DateTime.UtcNow.AddSeconds(timeout);
        while (!condition() && DateTime.UtcNow < end)
            yield return PollInterval;
    }

    /// <param name="earned">Gil or, for deliveries, company seals.</param>
    protected void Succeed(ItemStack stack, CleanupAction action, int quantity, long earned)
    {
        this.failuresInARow = 0;
        this.Done++;
        this.Note($"{action}: {stack.Def.Name} x{quantity}, {earned:N0}");
        if (action == CleanupAction.Deliver)
            this.Seals += earned;
        else
            this.Gil += earned;
        this.Host.History.Add(new HistoryEntry(DateTime.Now, action, stack.Def.Id, stack.Def.Name, stack.Def.IconId, stack.IsHq, quantity, earned, this.Practice));
    }

    protected void RecordPriceChange(ItemStack stack, int oldPrice, int newPrice)
    {
        this.failuresInARow = 0;
        this.Done++;
        this.Note($"New price: {stack.Def.Name}, {oldPrice:N0} to {newPrice:N0}");
        this.Host.History.Add(new HistoryEntry(
            DateTime.Now, CleanupAction.Market, stack.Def.Id, stack.Def.Name, stack.Def.IconId, stack.IsHq, stack.Quantity, newPrice, this.Practice, oldPrice));
    }

    protected void Skip(ItemStack stack, string reason)
    {
        this.Skipped++;
        this.Note($"Skipped {stack.Def.Name}: {reason}");
    }

    /// <summary>Remembers a detail for the plugin log and for reports.</summary>
    protected void Note(string text)
    {
        Svc.Log.Information(text);
        if (this.log.Count < MaxLogLines)
            this.log.Add($"{DateTime.Now:HH:mm:ss} {text}");
    }

    /// <summary>Skips an item the game did not respond to, and gives up when that keeps happening.</summary>
    /// <param name="since">When the plugin asked for it. Anything the game has complained about after that is the likely reason.</param>
    protected void Fail(ItemStack stack, string reason, DateTime? since = null)
    {
        if (since is { } time && GameErrors.Since(time) is { } error)
            reason = $"{reason}, it says \"{error}\"";
        this.Skip(stack, reason);
        this.Note($"Slot {stack.Container}/{stack.Slot}, open windows: {string.Join(", ", GameUi.VisibleWindows())}");
        if (++this.failuresInARow >= MaxFailuresInARow)
            throw new RunAbortedException($"Stopped after {MaxFailuresInARow} items in a row failed. Last problem: {reason}");
    }

    /// <summary>Turns part of a stack into one of its own, so that the rest can stay. Hands over null when that did not work.</summary>
    protected IEnumerable<float> SplitOff(ItemStack stack, int quantity, Action<ItemStack?> done)
    {
        var free = InventoryReader.FreeBagSlots();
        if (free.Count == 0)
        {
            done(null);
            yield break;
        }

        // Nullable, as the very first bag slot equals the default value.
        (uint Container, int Slot)? Find() => free.Cast<(uint Container, int Slot)?>()
            .FirstOrDefault(s => InventoryReader.Peek(s!.Value.Container, s.Value.Slot) == (stack.Def.Id, quantity));

        GameActions.Split(stack.Container, stack.Slot, quantity);
        foreach (var wait in WaitFor(() => Find() is not null, 4))
            yield return wait;
        yield return this.Pause;

        var part = Find() is { } found ? this.Host.ReadSlot(found.Container, found.Slot) : null;
        done(part is not null && part.IsHq == stack.IsHq ? part : null);
    }

    protected static bool SlotChanged(ItemStack stack)
    {
        var (itemId, quantity) = InventoryReader.Peek(stack.Container, stack.Slot);
        return itemId != stack.Def.Id || quantity != stack.Quantity;
    }
}

/// <summary>What runners need from the rest of the plugin.</summary>
internal interface IRunnerHost
{
    Configuration Config { get; }

    History History { get; }

    /// <summary>
    /// Reads the slot again and decides afresh. Returns null unless the same item is still there, the decision is unchanged,
    /// nothing protects it by now, and enough remains if the given quantity leaves.
    /// </summary>
    Verdict? Revalidate(Verdict planned, int quantity);

    /// <summary>True when every copy of an item in bags and armoury chest is ticked and has the same verdict.</summary>
    bool AllCopiesHave(uint itemId, CleanupAction action);

    ItemDef? FindItem(uint itemId);

    List<ItemStack> ReadBags();

    List<ItemStack> ReadContainers(IEnumerable<InventoryType> containers);

    /// <summary>Items in the bags that may go into storage: not on ignored pages, and not about to be sold.</summary>
    List<ItemStack> ReadStorableItems();

    /// <summary>Items in an open storage that would not be kept if they were in the bags.</summary>
    List<ItemStack> ReadJunk(IEnumerable<InventoryType> containers);

    /// <summary>Remembers what came out of a desynthesis.</summary>
    void LearnDesynthesis(ItemDef source, IReadOnlyList<(uint ItemId, int Quantity)> results);

    /// <summary>Keeps a stack unticked after the plugin moved it to another slot.</summary>
    void FollowMove(ItemStack stack, uint container, int slot);

    /// <summary>Applies the configured order to bags and armoury chest.</summary>
    int ApplyOrder();

    /// <summary>Items in the bags, except on pages that the player wants left alone.</summary>
    List<ItemStack> ReadMovableItems();

    ItemStack? ReadSlot(uint container, int slot);

    MarketQuote? GetQuote(uint itemId);

    /// <summary>Requests whatever prices are missing. Returns true once there is nothing left to wait for.</summary>
    bool HasQuotes(IEnumerable<uint> itemIds);
}
