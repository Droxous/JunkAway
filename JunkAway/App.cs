using System.IO;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Inventory;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using JunkAway.Core;
using JunkAway.Game;
using JunkAway.Runners;
using JunkAway.Services;
using GrandCompany = JunkAway.Game.GrandCompany;
using Item = Lumina.Excel.Sheets.Item;

namespace JunkAway;

/// <summary>Ties reading, deciding and acting together.</summary>
internal sealed class App : IApp, IRunnerHost, IDisposable
{
    private static readonly TimeSpan ScanInterval = TimeSpan.FromSeconds(0.4);
    private static readonly TimeSpan IdleScanInterval = TimeSpan.FromSeconds(5);

    /// <summary>Longer than a sale takes, but not so long that something stays for good because another plugin forgot about it.</summary>
    private static readonly TimeSpan WantedTime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan StorageInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan AutoSellPatience = TimeSpan.FromSeconds(20);

    private static readonly Obstacle AnotherRun = new("Already running", "Another run is in progress");
    private static readonly Obstacle NotLearned = new("Not learned yet", "Do the level 19 quest \"Forging the Spirit\" first. Swynbroes gives it at The Bonfire in Central Thanalan");

    private readonly ItemCatalog catalog = new();
    private readonly MarketService market = new();
    private readonly AutoRetainer autoRetainer = new();
    private readonly InventoryReader reader;
    private readonly History history;
    private readonly JsonFile<SalesLedger> ledgerFile;
    private readonly JsonFile<DesynthYields> yieldsFile;
    private readonly DesynthYields yields;
    private readonly Dictionary<string, SeenStorage> seenStorages = [];
    private bool storagesChanged;
    private int judgedMarketVersion;
    private DateTime lastJudgement;
    private Dictionary<GearSlot, int> armouryFree = [];
    private HashSet<(uint Container, int Slot)> movable = [];

    /// <summary>True while the bags are being organized because another run has just finished.</summary>
    private bool isFollowUp;

    /// <summary>True while the run is a sale that another plugin asked for.</summary>
    private bool isForPlugin;
    private HashSet<uint> wantedItems = [];
    private DateTime wantedUntil;

    private readonly HashSet<(uint Container, int Slot, uint Item)> deselected = [];
    private readonly Dictionary<InventoryType, (uint, int)[]> previousOrder = [];

    private Runner? runner;
    private IEnumerator<float>? steps;
    private DateTime nextStep;

    private readonly QuestItems questItems = new();
    private readonly ICallGateSubscriber<bool> shopperIsBusy = Svc.PluginInterface.GetIpcSubscriber<bool>("TirelessShopper.IsBusy");
    private bool dirty = true;
    private int seenMarketVersion;
    private DateTime lastScan;
    private bool shopWasOpen;
    private DateTime? autoSellUntil;
    private DateTime? organizeAt;
    private Obstacle? vendorObstacle;
    private Obstacle? marketObstacle;
    private Obstacle? discardObstacle;
    private Obstacle? deliverObstacle;
    private Obstacle? desynthObstacle;
    private Obstacle? storeObstacle;
    private Obstacle? extractObstacle;
    private Obstacle? bellObstacle;

    /// <summary>The retainer whose listings are on screen, once they have been read.</summary>
    private ulong watchedRetainer;
    private DateTime? listingsOpenSince;
    private DateTime lastLook;
    private DateTime lastStorageLook;
    private bool ledgerChanged;
    private string? lastReport;

    public App()
    {
        this.Config = Svc.PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (this.Config.Organize.Groups.Count == 0)
            this.Config.Organize.Groups = OrganizeSettings.DefaultGroups();

        if (this.Config.Upgrade())
            Svc.PluginInterface.SavePluginConfig(this.Config);

        this.reader = new InventoryReader(this.catalog, this.Config);
        this.history = new History(Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "history.json"));
        this.ledgerFile = new JsonFile<SalesLedger>(Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "sales.json"));
        this.Ledger = this.ledgerFile.Load();
        this.yieldsFile = new JsonFile<DesynthYields>(Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "desynthesis.json"));
        this.yields = this.yieldsFile.Load();

        GameErrors.Start();
        Svc.Framework.Update += this.OnUpdate;
        Svc.GameInventory.InventoryChanged += this.OnInventoryChanged;
        Svc.ClientState.Logout += this.OnLogout;
        Svc.ClientState.TerritoryChanged += this.OnTerritoryChanged;
    }

    public Configuration Config { get; }

    public bool IsReady { get; private set; }

    /// <summary>Set by the plugin while any window that shows live data is visible.</summary>
    public bool IsWatched { get; set; }

    public string WorldName { get; private set; } = string.Empty;

    public float Scale => ImGuiHelpers.GlobalScale;

    public bool PricesLoading => this.market.IsLoading;

    public string? PriceError => this.market.Error;

    public IReadOnlyList<Verdict> Verdicts { get; private set; } = [];

    public IReadOnlyList<PlannedListing> Listings { get; private set; } = [];

    public IReadOnlyList<Verdict> Extractable { get; private set; } = [];

    public IReadOnlyList<StorageView> Storages { get; private set; } = [];

    public SalesLedger Ledger { get; }

    public ulong Character => Svc.PlayerState.ContentId;

    public IReadOnlyList<Swap> Swaps { get; private set; } = [];

    public int? FreeMarketSlots { get; private set; }

    public IReadOnlyDictionary<uint, JobInfo> Jobs { get; private set; } = new Dictionary<uint, JobInfo>();

    public IReadOnlyList<OrganizeSection> Sections { get; private set; } = [];

    public IReadOnlyList<HistoryEntry> History => this.history.Entries;

    History IRunnerHost.History => this.history;

    public RunView? Run { get; private set; }

    /// <summary>What became of the last sale that another plugin asked for.</summary>
    public (SaleState State, int Done, int Skipped, int Total, string Message) LastSale { get; private set; } = (SaleState.None, 0, 0, 0, "Nothing was sold for another plugin yet");

    /// <summary>True as well while a sale is about to start by itself, or the bags are put in order afterwards.</summary>
    public bool IsBusy => this.runner is not null || this.autoSellUntil is not null;

    public bool CanUndoOrganize => this.previousOrder.Count > 0 && this.runner is null;

    public void Dispose()
    {
        Svc.Framework.Update -= this.OnUpdate;
        Svc.GameInventory.InventoryChanged -= this.OnInventoryChanged;
        Svc.ClientState.Logout -= this.OnLogout;
        Svc.ClientState.TerritoryChanged -= this.OnTerritoryChanged;
        this.EndRun("Plugin unloaded", isError: false, announce: false);
        this.SaveLedger();
        GameErrors.Stop();
        this.autoRetainer.Dispose();
        this.market.Dispose();
    }

    public void ConfigChanged()
    {
        Svc.PluginInterface.SavePluginConfig(this.Config);
        this.dirty = true;
        this.storagesChanged = true;
        this.lastScan = DateTime.MinValue;
    }

    public void RefreshPrices() => this.RequestPrices(force: true);

    public void SetSelected(IEnumerable<Verdict> verdicts, bool selected)
    {
        foreach (var verdict in verdicts)
        {
            if (selected)
                this.deselected.Remove(KeyOf(verdict.Stack));
            else
                this.deselected.Add(KeyOf(verdict.Stack));
        }

        this.PlanListings();
    }

    public bool IsSelected(Verdict verdict) => !this.deselected.Contains(KeyOf(verdict.Stack));

    public void SetRule(uint itemId, bool hq, RuleAction? action)
    {
        this.Config.Cleanup.Rules.Set(itemId, hq, action);
        this.ConfigChanged();
    }

    public Obstacle? WhyNot(CleanupAction action)
    {
        if (this.runner is not null)
            return AnotherRun;
        if (action == CleanupAction.Extract && !Extraction.IsUnlocked)
            return NotLearned;
        if (this.Config.PracticeMode)
            return null;

        return action switch
        {
            CleanupAction.Vendor => this.vendorObstacle,
            CleanupAction.Market => this.marketObstacle,
            CleanupAction.Deliver => this.deliverObstacle,
            CleanupAction.Desynth => this.desynthObstacle,
            CleanupAction.Extract => this.extractObstacle,
            _ => this.discardObstacle,
        };
    }

    public void Start(CleanupAction action)
    {
        if (!this.IsReady || this.WhyNot(action) is not null)
            return;

        this.Start(action, this.TargetsOf(action), this.Listings);
    }

    private List<Verdict> TargetsOf(CleanupAction action) => action == CleanupAction.Extract
        ? this.Extractable.ToList()
        : this.Verdicts.Where(v => v.Action == action && this.IsSelected(v)).ToList();

    /// <summary>What may be sold without the player starting it. Whether spare gear may go is for the player to say.</summary>
    private List<Verdict> UnattendedSales() => this.TargetsOf(CleanupAction.Vendor).Where(v => v.Spare is null).ToList();

    private void Start(CleanupAction action, IReadOnlyList<Verdict> targets, IReadOnlyList<PlannedListing> listings)
    {
        if (targets.Count == 0)
            return;

        this.StartRun(action switch
        {
            CleanupAction.Vendor => new VendorRunner(this, targets),
            CleanupAction.Market => new MarketRunner(this, listings),
            CleanupAction.Extract => new ExtractRunner(this, targets),
            CleanupAction.Discard => new DiscardRunner(this, targets),
            CleanupAction.Deliver => new DeliveryRunner(this, targets),
            CleanupAction.Desynth => new DesynthRunner(this, targets),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        });
    }

    public Verdict? TestTarget(CleanupAction action)
    {
        // Parts of a stack need more steps, so whole ones make for the plainest test.
        var targets = this.TargetsOf(action).OrderBy(v => v.Reserved > 0).ThenBy(v => v.Value);
        return action == CleanupAction.Market
            ? targets.FirstOrDefault(v => this.Listings.Any(l => l.Verdict.Stack == v.Stack))
            : targets.FirstOrDefault();
    }

    public Obstacle? WhyNotTest(CleanupAction action) => this.Config.PracticeMode
        ? new Obstacle("Practice mode is on", "Switch practice mode off first. A test that touches nothing would not prove anything.")
        : this.WhyNot(action);

    public void Test(CleanupAction action, Verdict target)
    {
        if (this.IsReady && this.WhyNotTest(action) is null)
            this.Start(action, [target], this.Listings.Where(l => l.Verdict.Stack == target.Stack).Take(1).ToList());
    }

    public string? Report => this.lastReport;

    public Obstacle? WhyNotRound
    {
        get
        {
            if (this.runner is not null)
                return AnotherRun;
            var parts = this.Config.Round;
            if (parts.IsEmpty)
                return new Obstacle("Nothing chosen", "Choose at least one thing to do");
            if (!this.Config.PracticeMode || parts.UpdatePrices)
                return this.bellObstacle;
            return parts is { List: false, Sell: false } ? new Obstacle("Nothing to practice", "Storing duplicates cannot be practiced") : null;
        }
    }

    public void StartRound()
    {
        if (!this.IsReady || this.WhyNotRound is not null)
            return;

        this.Refresh();
        this.StartRun(new RoundRunner(this, this.Config.Round, this.TargetsOf(CleanupAction.Vendor), this.Listings, this.Config.StoreStartsNewStacks));
    }

    public Obstacle? WhyNotFetch => this.runner is not null ? AnotherRun : this.storeObstacle;

    public void FetchJunk()
    {
        if (!this.IsReady || this.WhyNotFetch is not null)
            return;

        this.Refresh();
        this.StartRun(new FetchRunner(this));
    }

    public SpacePlan PlanSpace(int slots) => SpacePlanner.Plan(
        slots, this.Verdicts, this.armouryFree, this.Storages, this.Config.Cleanup.Rules, this.Config.StoreStartsNewStacks, this.IsSelected,
        s => this.movable.Contains((s.Container, s.Slot)));

    public string? WhyNotUpdatePrices => this.runner is not null ? AnotherRun.Detail : this.marketObstacle?.Detail;

    public void UpdatePrices()
    {
        if (this.IsReady && this.WhyNotUpdatePrices is null)
            this.StartRun(new RepriceRunner(this));
    }

    public string? WhyNotStore => this.runner is not null ? AnotherRun.Detail : this.storeObstacle?.Detail;

    public void StoreDuplicates()
    {
        if (!this.IsReady || this.WhyNotStore is not null)
            return;

        this.Refresh();
        this.StartRun(new StorageRunner(this, this.Config.StoreStartsNewStacks));
    }

    /// <summary>Reads everything again if that has not just happened. Without an open window, nothing else keeps it up to date.</summary>
    public void Refresh()
    {
        if (this.IsReady && (this.dirty || DateTime.UtcNow - this.lastScan > ScanInterval))
            this.Scan();
    }

    /// <summary>Sells to the open vendor by the player's rules, but never past the switches that keep a sale from starting by itself.</summary>
    public (SellAnswer Answer, string Message) SellForPlugin()
    {
        var obstacle = this.WhyNot(CleanupAction.Vendor);
        var (answer, targets) = this.AnswerPlugin(obstacle is null);
        if (answer == SellAnswer.Started)
        {
            this.isForPlugin = true;
            this.Start(CleanupAction.Vendor, targets, []);
        }

        return (answer, this.Explain(answer, obstacle));
    }

    /// <summary>Keeps what another plugin still needs, until it names something else or has not asked for a while.</summary>
    public void KeepForPlugin(IEnumerable<uint> itemIds)
    {
        var isOver = DateTime.UtcNow >= this.wantedUntil;
        var items = itemIds.ToHashSet();
        this.wantedUntil = DateTime.UtcNow + WantedTime;
        if (!isOver && items.SetEquals(this.wantedItems))
            return;

        this.wantedItems = items;
        this.MarkDirty();
    }

    /// <summary>What a sale would do if a shop was open. Whoever asks can save the way there.</summary>
    public (SellAnswer Answer, int Stacks, string Message) PreviewSale()
    {
        var (answer, targets) = this.AnswerPlugin(canSell: true);
        return (answer, answer == SellAnswer.Started ? targets.Count : 0, answer == SellAnswer.Started ? "Something can be sold" : this.Explain(answer, null));
    }

    private (SellAnswer Answer, List<Verdict> Targets) AnswerPlugin(bool canSell)
    {
        var needsPlayer = this.Config.PracticeMode || this.Config.AsksBefore(CleanupAction.Vendor);
        if (!needsPlayer && !this.IsBusy && canSell)
            this.Refresh();
        var targets = this.UnattendedSales();
        // Many things stay or go whatever they are worth. Only the others have to wait for their price.
        var hasPrices = !this.Verdicts.Any(v => v.NeedsPrice);
        var isReady = this.IsReady && PluginCalls.IsReady(hasPrices, this.market.Error is not null, targets.Count > 0);
        return (PluginCalls.Decide(needsPlayer, this.IsBusy, canSell, isReady, targets.Count > 0), targets);
    }

    private string Explain(SellAnswer answer, Obstacle? obstacle) => answer switch
    {
        SellAnswer.Started => "Started",
        SellAnswer.NothingToSell => this.TargetsOf(CleanupAction.Deliver).Count is > 0 and var pieces
            ? $"Nothing to sell, but {pieces:N0} pieces of gear are waiting for your Grand Company"
            : this.TargetsOf(CleanupAction.Vendor).Count is > 0 and var spare
                ? $"Nothing to sell, but {spare:N0} pieces of spare gear can go when you start the sale yourself"
                : "Nothing to do",
        SellAnswer.Busy => AnotherRun.Detail,
        SellAnswer.NotReady => this.market.Error is { } error ? $"There are no prices: {error}" : "Prices are still loading",
        SellAnswer.NotPossible => obstacle?.Detail ?? "Not possible right now",
        _ => this.Config.PracticeMode ? "Practice mode is on" : "JunkAway asks before it sells",
    };

    /// <summary>Only ends what a plugin has started. Whatever the player runs goes on.</summary>
    public bool StopForPlugin()
    {
        if (!this.isForPlugin)
            return false;

        this.EndRun("Stopped by another plugin", isError: false);
        return true;
    }

    public void StopRun() => this.EndRun("Stopped by you", isError: false);

    public void DismissRun()
    {
        if (this.runner is null)
            this.Run = null;
    }

    public void Organize(bool stowGear)
    {
        if (!this.IsReady || this.runner is not null)
            return;

        // The order depends on the jobs, which are unknown until the first scan.
        this.Refresh();
        this.StartRun(new TidyRunner(this, this.Config.MergeStacksBeforeOrganizing, stowGear));
    }

    public void MakeRoom(bool stowGear)
    {
        if (!this.IsReady || this.runner is not null)
            return;

        this.Refresh();
        this.StartRun(new TidyRunner(this, mergeStacks: true, stowGear, arrange: false));
    }

    public void UndoOrganize()
    {
        foreach (var (type, before) in this.previousOrder)
        {
            if (ItemOrder.Read(type) is not { } now || now.Length != before.Length)
                continue;

            var positions = now.Index().ToDictionary(e => e.Item, e => e.Index);
            ItemOrder.Apply(type, before.Select(slot => positions.GetValueOrDefault(slot, -1)).ToArray());
        }

        this.previousOrder.Clear();
        this.MarkDirty();
    }

    public void ClearHistory() => this.history.Clear();

    public ItemDef? FindItem(uint itemId) => this.catalog.Get(itemId);

    public IReadOnlyList<ItemDef> SearchItems(string text, int limit) => Svc.Data.GetExcelSheet<Item>()
        .Where(i => i.RowId >= 100 && !i.Name.IsEmpty && i.Name.ExtractText().Contains(text, StringComparison.CurrentCultureIgnoreCase))
        .Take(limit)
        .Select(i => this.catalog.Get(i.RowId))
        .OfType<ItemDef>()
        .ToList();

    public void DrawIcon(uint iconId, bool hq, Vector2 min, Vector2 max, float alpha)
    {
        if (!Svc.Textures.TryGetFromGameIcon(new GameIconLookup(iconId, hq), out var icon))
            return;

        var tint = ImGui.GetColorU32(new Vector4(1, 1, 1, alpha));
        ImGui.GetWindowDrawList().AddImageRounded(
            icon.GetWrapOrEmpty().Handle, min, max, Vector2.Zero, Vector2.One, tint, 4 * this.Scale, ImDrawFlags.RoundCornersAll);
    }

    public IDisposable PushIconFont() => ImRaii.PushFont(UiBuilder.IconFont);

    public Verdict? Revalidate(Verdict planned, int quantity)
    {
        var fresh = this.reader.ReadSlot(planned.Stack.Container, planned.Stack.Slot);
        if (fresh is null || !planned.Stack.IsSameAs(fresh))
            return null;

        // Unticking an item saves it even when the run has already started.
        if (!this.IsSelected(planned))
            return null;

        // Listings may take several bites out of one stack, everything else has to match what the player saw.
        if (planned.Action != CleanupAction.Market && fresh.Quantity != planned.Stack.Quantity)
            return null;

        var keep = this.Config.Cleanup.Rules.AmountToKeep(fresh.Def.Id);
        if (keep > 0 && InventoryReader.CountOf(fresh.Def.Id) - quantity < keep)
            return null;

        var verdict = this.Evaluate(fresh, this.CreateContext());
        return verdict.Action == planned.Action ? verdict : null;
    }

    public bool AllCopiesHave(uint itemId, CleanupAction action)
    {
        var context = this.CreateContext();
        var copies = this.reader.ReadAll(includeArmoury: true).Where(s => s.Def.Id == itemId).ToList();

        // Which quality stays matters to someone who wants to keep some.
        if (this.Config.Cleanup.Rules.AmountToKeep(itemId) > 0 && copies.Select(s => s.IsHq).Distinct().Count() > 1)
            return false;
        return copies.All(s =>
            (s.Area == BagArea.Inventory || this.Config.Cleanup.IncludeArmoury)
            && !this.deselected.Contains(KeyOf(s))
            && this.Evaluate(s, context).Action == action);
    }

    public List<ItemStack> ReadBags() => this.reader.ReadAll(includeArmoury: false);

    public List<ItemStack> ReadContainers(IEnumerable<InventoryType> containers) => this.reader.Read(containers);

    public List<ItemStack> ReadStorableItems()
    {
        var context = this.CreateContext();
        return this.ReadMovableItems().Where(s => this.Evaluate(s, context).Action == CleanupAction.Keep).ToList();
    }

    public List<ItemStack> ReadJunk(IEnumerable<InventoryType> containers)
    {
        var context = this.CreateContext();
        return this.reader.Read(containers).Where(s => this.EvaluateStored(s, context).Action != CleanupAction.Keep).ToList();
    }

    public void LearnDesynthesis(ItemDef source, IReadOnlyList<(uint ItemId, int Quantity)> results)
    {
        // Something always comes out, so nothing means that it could not be seen.
        if (results.Count == 0)
            return;

        this.yields.Record(source, results);
        this.yieldsFile.Save(this.yields);
    }

    public List<ItemStack> ReadMovableItems()
    {
        var stacks = this.reader.ReadAll(includeArmoury: false);
        var ignoredPages = this.Config.Organize.IgnoredPages;
        if (ignoredPages.Count == 0)
            return stacks;

        // Pages are what the player sees. While that is unknown, nothing may move.
        if (ItemOrder.Read(InventoryType.Inventory1) is not { } order)
            return [];

        var ignored = order.Where((_, position) => ignoredPages.Contains(position / Organizer.PageSize)).ToHashSet();
        return stacks.Where(s => !ignored.Contains((s.Container, s.Slot))).ToList();
    }

    public ItemStack? ReadSlot(uint container, int slot) => this.reader.ReadSlot(container, slot);

    public MarketQuote? GetQuote(uint itemId) => this.market.Get(itemId);

    public bool HasQuotes(IEnumerable<uint> itemIds)
    {
        var wanted = itemIds.ToList();
        this.market.Request(Svc.PlayerState.HomeWorld.RowId, wanted, force: false);
        return !this.market.IsLoading && (this.market.Error is not null || wanted.All(id => this.market.Get(id) is not null));
    }

    public void FollowMove(ItemStack stack, uint container, int slot)
    {
        if (this.deselected.Contains(KeyOf(stack)))
            this.deselected.Add((container, slot, stack.RuleKey));
    }

    public int ApplyOrder()
    {
        var moved = 0;
        var remembered = new Dictionary<InventoryType, (uint, int)[]>();
        var stacks = this.reader.ReadAll(includeArmoury: true);
        foreach (var type in OrganizedTypes)
        {
            if (ItemOrder.Read(type) is not { } order || this.CreateSection(type, order, stacks) is not { Moved: > 0 } section)
                continue;
            if (!ItemOrder.Apply(type, section.Arrangement.Sources))
                continue;
            remembered[type] = order;
            moved += section.Moved;
        }

        if (moved > 0)
        {
            this.previousOrder.Clear();
            foreach (var (type, order) in remembered)
                this.previousOrder[type] = order;
            this.MarkDirty();
        }

        return moved;
    }

    private static IEnumerable<InventoryType> OrganizedTypes => InventoryReader.Armoury.Prepend(InventoryType.Inventory1);

    private static string SectionName(InventoryType type) => type switch
    {
        InventoryType.Inventory1 => OrganizeSection.InventoryName,
        InventoryType.ArmoryMainHand => "Main hand",
        InventoryType.ArmoryOffHand => "Off-hand",
        InventoryType.ArmoryHead => "Head",
        InventoryType.ArmoryBody => "Body",
        InventoryType.ArmoryHands => "Hands",
        InventoryType.ArmoryLegs => "Legs",
        InventoryType.ArmoryFeets => "Feet",
        InventoryType.ArmoryEar => "Earrings",
        InventoryType.ArmoryNeck => "Necklaces",
        InventoryType.ArmoryWrist => "Bracelets",
        InventoryType.ArmoryRings => "Rings",
        InventoryType.ArmorySoulCrystal => "Soul crystals",
        _ => type.ToString(),
    };

    private static (uint Container, int Slot, uint Item) KeyOf(ItemStack stack) => (stack.Container, stack.Slot, stack.RuleKey);

    private OrganizeSection CreateSection(InventoryType type, (uint Container, int Slot)[] order, List<ItemStack> stacks)
    {
        var bySlot = stacks.ToDictionary(s => (s.Container, s.Slot));
        var items = new List<PlacedItem>();
        for (var i = 0; i < order.Length; i++)
        {
            if (bySlot.TryGetValue(order[i], out var stack))
                items.Add(new PlacedItem(i, stack));
        }

        var arrangement = type == InventoryType.Inventory1
            ? Organizer.ArrangeInventory(items, order.Length, this.Config.Organize, this.Jobs)
            : Organizer.ArrangeArmoury(items, order.Length, this.Config.Organize, this.Jobs);
        return new OrganizeSection(SectionName(type), order.Length, items, arrangement);
    }

    private AdvisorContext CreateContext() => new(this.reader.Gearsets, this.Jobs, DateTimeOffset.UtcNow)
    {
        CanDeliver = GrandCompany.CanDeliver,
        QuestItems = this.questItems.Read(),
        WantedItems = DateTime.UtcNow < this.wantedUntil ? this.wantedItems : [],
        DesynthSkills = Desynthesis.ReadSkills(this.Jobs),
        LevelCap = this.catalog.LevelCap,
        ReadGear = () => this.reader.Read([.. InventoryReader.Bags, .. InventoryReader.Armoury, InventoryType.EquippedItems]),
        DesynthValue = def => this.yields.Estimate(def, this.MaterialValue),
    };

    private Verdict Evaluate(ItemStack stack, AdvisorContext context) =>
        Advisor.Evaluate(stack, this.market.Get(stack.Def.Id), this.Config.Cleanup, context);

    /// <summary>That can be thousands of items, too many to go through again after every single move.</summary>
    private void JudgeStorages(AdvisorContext context)
    {
        if (!this.storagesChanged && this.judgedMarketVersion == this.market.Version && DateTime.UtcNow - this.lastJudgement < StorageInterval)
            return;

        this.storagesChanged = false;
        this.judgedMarketVersion = this.market.Version;
        this.lastJudgement = DateTime.UtcNow;
        this.Storages = this.seenStorages.Values
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new StorageView(s.Name, s.Size, s.IsOpen, s.Items.Select(i => this.EvaluateStored(i, context)).ToList()))
            .ToList();
    }

    private double? MaterialValue(uint itemId) =>
        this.catalog.Get(itemId) is { } def ? PriceAdvisor.MaterialValue(def, this.market.Get(itemId), this.Config.Cleanup.Market) : 0;

    /// <summary>What the player wants to keep some of is best left alone where it is.</summary>
    private Verdict EvaluateStored(ItemStack stack, AdvisorContext context)
    {
        var verdict = this.Evaluate(stack, context);
        return verdict.Action != CleanupAction.Keep && this.Config.Cleanup.Rules.AmountToKeep(stack.Def.Id) > 0
            ? verdict with { Action = CleanupAction.Keep, Reason = "You want to keep some of these" }
            : verdict;
    }

    private void MarkDirty()
    {
        this.dirty = true;
        this.lastScan = DateTime.MinValue;
    }

    private void Scan()
    {
        this.lastScan = DateTime.UtcNow;
        this.dirty = false;
        this.seenMarketVersion = this.market.Version;
        this.WorldName = Svc.PlayerState.HomeWorld.ValueNullable?.Name.ExtractText() ?? string.Empty;
        this.Jobs = ItemCatalog.ReadJobs();

        var stacks = this.reader.ReadAll(includeArmoury: true);
        var context = this.CreateContext();
        var verdicts = stacks
            .Where(s => s.Area == BagArea.Inventory || this.Config.Cleanup.IncludeArmoury)
            .Select(s => this.Evaluate(s, context))
            .ToList();
        this.Verdicts = Advisor.Reserve(verdicts, this.Config.Cleanup.Rules);
        this.Extractable = stacks.Where(s => s.CanExtract && !this.Config.Cleanup.Rules.IsLocked(s)).Select(s => this.Evaluate(s, context)).ToList();
        this.JudgeStorages(context);
        this.movable = this.ReadMovableItems().Select(s => (s.Container, s.Slot)).ToHashSet();
        this.armouryFree = Enum.GetValues<GearSlot>()
            .Where(slot => InventoryReader.ArmourySectionOf(slot) is not null)
            .ToDictionary(slot => slot, slot => InventoryReader.FreeSlots([InventoryReader.ArmourySectionOf(slot)!.Value]).Count);
        this.deselected.IntersectWith(stacks.Select(KeyOf));
        this.PlanListings();
        this.RequestPrices(force: false);

        // The game may be busy sorting an area. Leave that one out for now.
        var sections = new List<OrganizeSection>();
        foreach (var type in OrganizedTypes)
        {
            if (ItemOrder.Read(type) is { } order)
                sections.Add(this.CreateSection(type, order, stacks));
        }

        this.Sections = sections;
    }

    private void PlanListings()
    {
        var settings = this.Config.Cleanup.Market;
        this.Listings = MarketPlanner.Plan(this.Verdicts.Where(this.IsSelected), settings);

        // Until every retainer has been looked at, nobody knows how many slots are free.
        var character = this.Character;
        var hired = GameActions.ReadAvailableRetainerIds();
        this.Swaps = (this.FreeMarketSlots = this.Ledger.FreeSlots(character, hired)) is { } free
            ? SwapAdvisor.Suggest(this.Ledger.Hired(character, hired), this.Listings, free, this.market.Get, settings)
            : [];
    }

    /// <summary>Retainers only sell on the home world, so that is the one market whose prices matter.</summary>
    private void RequestPrices(bool force) => this.market.Request(
        Svc.PlayerState.HomeWorld.RowId,
        this.Verdicts
            .Concat(this.Storages.SelectMany(s => s.Items))
            .Select(v => v.Stack.Def.Id)
            .Concat(this.Ledger.Retainers.Values.Where(r => r.Owner == this.Character).SelectMany(r => r.Items).Select(i => i.ItemId))
            .Concat(this.Config.Cleanup.Policies.Values.Any(p => p.Desynth) ? this.yields.Materials : [])
            .Where(id => this.catalog.Get(id) is { Marketable: true }),
        force);

    /// <summary>Keeps track of what the retainers have for sale while the player, or a run, has their listings open.</summary>
    private void UpdateLedger()
    {
        var now = DateTime.UtcNow;
        if (!GameUi.IsOpen("RetainerSellList"))
        {
            this.watchedRetainer = 0;
            this.listingsOpenSince = null;
            this.SaveLedger();
            return;
        }

        // Right after the window opens, some of it may still be on its way.
        this.listingsOpenSince ??= now;
        if (now - this.listingsOpenSince < TimeSpan.FromSeconds(0.3) || now - this.lastLook < TimeSpan.FromSeconds(0.2))
            return;

        this.lastLook = now;
        if (GameActions.ActiveRetainer is not { } retainer || GameActions.ReadListings() is not { } listings || listings.Any(l => l.UnitPrice <= 0))
            return;

        var stillOpen = this.watchedRetainer == retainer.Id;
        if (!stillOpen && (listings.Count != retainer.Listings
                || (now - this.listingsOpenSince < TimeSpan.FromSeconds(3) && this.Ledger.LooksLikeAnother(retainer.Id, listings))))
            return;

        this.watchedRetainer = retainer.Id;
        if (this.Ledger.Observe(retainer.Id, retainer.Name, this.Character, listings, now, stillOpen))
        {
            this.ledgerChanged = true;
            this.dirty = true;
        }
    }

    private void SaveLedger()
    {
        if (!this.ledgerChanged)
            return;

        this.ledgerChanged = false;
        this.ledgerFile.Save(this.Ledger);
    }

    /// <summary>Remembers what is in an open storage, as the game forgets it when the window closes.</summary>
    private void UpdateStorages()
    {
        var now = DateTime.UtcNow;
        if (now - this.lastStorageLook < TimeSpan.FromSeconds(1))
            return;
        this.lastStorageLook = now;

        (string? Key, string Name, IReadOnlyList<InventoryType> Containers) open = StorageAccess.IsRetainerOpen && GameActions.ActiveRetainer is { } retainer
            ? (retainer.Id.ToString(), retainer.Name, StorageAccess.RetainerPages)
            : StorageAccess.IsSaddlebagOpen ? ("saddlebag", "Saddlebag", StorageAccess.Saddlebags) : (null, string.Empty, []);
        foreach (var (key, seen) in this.seenStorages)
        {
            if (seen.IsOpen != (key == open.Key))
            {
                seen.IsOpen = key == open.Key;
                this.dirty = this.storagesChanged = true;
            }
        }

        if (open.Key is null || !StorageAccess.IsLoaded(open.Containers))
            return;

        var items = this.reader.Read(open.Containers);
        if (this.seenStorages.TryGetValue(open.Key, out var known) && known.Items.SequenceEqual(items, SameSlot.Instance))
            return;

        this.seenStorages[open.Key] = new SeenStorage(open.Name, open.Containers.Sum(InventoryReader.SizeOf), items) { IsOpen = true };
        this.dirty = this.storagesChanged = true;
    }

    private sealed record SeenStorage(string Name, int Size, List<ItemStack> Items)
    {
        public bool IsOpen { get; set; }
    }

    private sealed class SameSlot : IEqualityComparer<ItemStack>
    {
        public static readonly SameSlot Instance = new();

        public bool Equals(ItemStack? a, ItemStack? b) => GetKey(a).Equals(GetKey(b));

        public int GetHashCode(ItemStack stack) => GetKey(stack).GetHashCode();

        private static (uint?, int?, uint?, int?) GetKey(ItemStack? stack) => (stack?.Container, stack?.Slot, stack?.RuleKey, stack?.Quantity);
    }

    private void OnUpdate(IFramework framework)
    {
        this.IsReady = InventoryReader.IsReady;
        if (!this.IsReady)
        {
            this.EndRun("Logged out", isError: true);
            return;
        }

        this.UpdateObstacles();
        this.UpdateLedger();
        this.UpdateStorages();
        this.UpdateAutomation();
        this.UpdateRun();

        var needed = this.IsWatched || this.runner is not null || this.autoSellUntil is not null;
        var changed = this.dirty || this.seenMarketVersion != this.market.Version;
        if (needed && DateTime.UtcNow - this.lastScan > (changed ? ScanInterval : IdleScanInterval))
            this.Scan();
    }

    private void UpdateObstacles()
    {
        var busy = GameUi.IsBusy
            ? new Obstacle("Not possible right now", "Not possible in combat, while crafting, gathering or trading, in a cutscene, or between zones")
            : null;
        this.vendorObstacle = busy ?? (GameActions.VendorSource == VendorSource.None
            ? new Obstacle("Open a vendor first", "Talk to a vendor who opens a shop window, or open a retainer's inventory")
            : null);
        this.marketObstacle = busy ?? (GameUi.IsOpen("RetainerSellList") || GameUi.IsOpen("RetainerList")
            ? null
            : new Obstacle("Open a summoning bell", "Use a summoning bell first, so that the list of your retainers is open"));
        this.discardObstacle = busy;
        this.deliverObstacle = !GrandCompany.CanDeliver
            ? new Obstacle("Needs a higher rank", "Needs the rank of Sergeant Second Class in a Grand Company")
            : busy ?? (GrandCompany.IsExpertDeliveryOpen
                ? null
                : new Obstacle("Open expert delivery", "Talk to the personnel officer of your Grand Company and open the expert delivery list"));
        this.desynthObstacle = busy ?? (Desynthesis.IsBlocked
            ? new Obstacle("Not possible right now", "Not possible while your character is busy or mounted")
            : null);
        this.extractObstacle = busy ?? (Desynthesis.IsBlocked
            ? new Obstacle("Not possible right now", "Not possible while your character is busy or mounted")
            : null);
        this.bellObstacle = busy ?? (GameUi.IsOpen("RetainerList")
            ? null
            : new Obstacle("Open a summoning bell", "Use a summoning bell first, so that the list of your retainers is open"));
        this.storeObstacle = busy ?? (StorageAccess.IsRetainerOpen || StorageAccess.IsSaddlebagOpen || GameUi.IsOpen("RetainerList")
            ? null
            : new Obstacle("Open your saddlebag", "Open your saddlebag, a retainer's inventory or a summoning bell first"));
    }

    /// <summary>Tireless Shopper opened the shop to buy something, and closes it again right after that.</summary>
    private bool IsShopperBusy
    {
        get
        {
            try
            {
                return this.shopperIsBusy.HasFunction && this.shopperIsBusy.InvokeFunc();
            }
            catch (Exception ex)
            {
                Svc.Log.Debug(ex, "Tireless Shopper does not answer");
                return false;
            }
        }
    }

    private void UpdateAutomation()
    {
        var shopOpen = GameUi.IsOpen("Shop");
        if (shopOpen && !this.shopWasOpen && this.Config is { SellWhenVendorOpens: true, PracticeMode: false } && this.runner is null && !this.IsShopperBusy)
        {
            this.autoSellUntil = DateTime.UtcNow + AutoSellPatience;
            this.MarkDirty();
        }

        this.shopWasOpen = shopOpen;
        if (this.autoSellUntil is { } deadline)
        {
            if (!shopOpen || DateTime.UtcNow > deadline)
            {
                this.autoSellUntil = null;
            }
            else if (!this.dirty && !this.market.IsLoading && this.seenMarketVersion == this.market.Version && this.WhyNot(CleanupAction.Vendor) is null)
            {
                this.autoSellUntil = null;
                this.Start(CleanupAction.Vendor, this.UnattendedSales(), []);
            }
        }

        if (this.organizeAt is { } time && DateTime.UtcNow > time && this.runner is null && !GameUi.IsBusy)
        {
            this.organizeAt = null;
            this.Jobs = ItemCatalog.ReadJobs();
            this.ApplyOrder();
        }
    }

    private void StartRun(Runner newRunner)
    {
        if (newRunner.UsesRetainers && newRunner is not { HonorsPracticeMode: true, Practice: true, ActsInPractice: false })
            this.autoRetainer.Pause();
        this.runner = newRunner;
        this.steps = newRunner.Execute().GetEnumerator();
        this.nextStep = DateTime.MinValue;
        this.ShowRun(newRunner.Status, isRunning: true, isError: false);
    }

    private void UpdateRun()
    {
        if (this.runner is null || this.steps is null || DateTime.UtcNow < this.nextStep)
            return;

        try
        {
            var practicing = this.runner is { HonorsPracticeMode: true, Practice: true, ActsInPractice: false };
            if (GameUi.IsBusy && !practicing)
                throw new RunAbortedException("Interrupted");
            if (this.Config.PracticeMode && this.runner is { HonorsPracticeMode: true, Practice: false })
                throw new RunAbortedException("Practice mode was switched on");

            if (this.steps.MoveNext())
            {
                this.nextStep = DateTime.UtcNow.AddSeconds(this.steps.Current);
                this.ShowRun(this.runner.Status, isRunning: true, isError: false);
            }
            else
            {
                this.EndRun(null, isError: false);
            }
        }
        catch (RunAbortedException ex)
        {
            this.EndRun(ex.Message, isError: true);
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, $"{this.runner?.Title} failed");
            this.EndRun("Unexpected error, see /xllog", isError: true);
        }
    }

    private void ShowRun(string status, bool isRunning, bool isError)
    {
        if (this.runner is { } r)
        {
            this.Run = new RunView(r.Title, status, r.Done, r.Skipped, r.Total, r.Gil, r is { Practice: true, HonorsPracticeMode: true }, isRunning, isError, r.Seals);
            if (this.isForPlugin && isRunning)
                this.LastSale = (SaleState.Running, r.Done, r.Skipped, r.Total, status);
        }
    }

    /// <param name="message">Why the run ended, or null when it simply finished.</param>
    private void EndRun(string? message, bool isError, bool announce = true)
    {
        if (this.runner is not { } ended)
            return;

        if (message is not null)
        {
            try
            {
                ended.CleanUp();
            }
            catch (Exception ex)
            {
                Svc.Log.Error(ex, "Could not clean up after a run");
            }
        }

        this.ShowRun(message ?? ended.Outcome ?? "Finished", isRunning: false, isError);

        if (this.isForPlugin)
        {
            this.LastSale = (message is null ? SaleState.Done : isError ? SaleState.Failed : SaleState.Stopped, ended.Done, ended.Skipped, ended.Total, this.Run!.Status);
            this.isForPlugin = false;
        }

        // Organizing afterwards must not replace the report about what the player is really interested in.
        if (!this.isFollowUp)
            this.lastReport = this.CreateReport(ended, message);
        this.isFollowUp = false;
        this.RememberResult(ended, message, isError);
        this.steps?.Dispose();
        (ended as IDisposable)?.Dispose();
        this.steps = null;
        this.runner = null;
        this.autoRetainer.Resume();
        this.history.Save();
        this.MarkDirty();

        if (announce && ended is not TidyRunner)
            Announce(this.Run!, message ?? ended.Outcome);
        if (message is null && this.Config.OrganizeAfterCleanup && ended is { Practice: false } and (VendorRunner or MarketRunner or DiscardRunner or DeliveryRunner or DesynthRunner or RoundRunner))
        {
            this.Organize(stowGear: false);
            this.isFollowUp = this.runner is not null;
        }
    }

    private static string VersionText => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "?";

    /// <summary>Everything needed to find out what went wrong, and nothing that tells who the player is.</summary>
    private string CreateReport(Runner run, string? message)
    {
        var lines = new List<string>
        {
            $"JunkAway {VersionText}, game language {Svc.ClientState.ClientLanguage}",
            $"{run.Title}: {run.Done} done, {run.Skipped} skipped of {run.Total}{(run.Practice && run.HonorsPracticeMode ? " (practice)" : string.Empty)}",
            $"Result: {message ?? run.Outcome ?? "finished"}",
        };
        lines.AddRange(run.Log);
        lines.Add($"Open windows at the end: {string.Join(", ", GameUi.VisibleWindows())}");

        var report = string.Join(Environment.NewLine, lines);
        var names = GameActions.ReadRetainers().Select(r => r.Name).Concat(this.Ledger.Retainers.Values.Select(r => r.Name));
        foreach (var name in names.Where(n => n.Length > 0).Distinct())
            report = report.Replace(name, "[retainer]", StringComparison.Ordinal);
        return report;
    }

    /// <summary>Notes whether a kind of run works in the game, which the test page then shows.</summary>
    private void RememberResult(Runner run, string? message, bool isError)
    {
        if (run.Action is not { } action || run.Practice || (run.Done == 0 && !isError && run.Skipped == 0))
            return;

        var problem = run.Done > 0 ? null : isError ? message : "The item was skipped";
        this.Config.Checks[action] = new ActionCheck(DateTime.Now, VersionText, problem);
        Svc.PluginInterface.SavePluginConfig(this.Config);
    }

    private static void Announce(RunView run, string? message)
    {
        var summary = $"{run.Title}: {run.Done} done";
        if (run.Skipped > 0)
            summary += $", {run.Skipped} skipped";
        if (run.Gil > 0)
            summary += $", {run.Gil:N0} gil";
        if (run.Seals > 0)
            summary += $", {run.Seals:N0} seals";
        if (run.Practice)
            summary += " (practice, nothing was touched)";
        if (message is not null)
            summary += $". {message}";

        Svc.Chat.Print(summary, "JunkAway");
        Svc.Notifications.AddNotification(new Notification
        {
            Title = "JunkAway",
            Content = summary,
            Type = run.IsError ? NotificationType.Warning : NotificationType.Success,
        });
    }

    private void OnInventoryChanged(IReadOnlyCollection<InventoryEventArgs> events) => this.dirty = true;

    private void OnLogout(int type, int code)
    {
        this.Verdicts = [];
        this.Listings = [];
        this.Sections = [];
        this.Extractable = [];
        this.Storages = [];
        this.Swaps = [];
        this.FreeMarketSlots = null;
        this.seenStorages.Clear();
        this.previousOrder.Clear();
        this.deselected.Clear();
        this.organizeAt = null;
        this.autoSellUntil = null;
        this.MarkDirty();
    }

    private void OnTerritoryChanged(uint territory)
    {
        if (this.Config.OrganizeOnZoneChange)
            this.organizeAt = DateTime.UtcNow.AddSeconds(4);
    }
}
