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
    private static readonly TimeSpan AutoSellPatience = TimeSpan.FromSeconds(20);

    private static readonly Obstacle AnotherRun = new("Already running", "Another run is in progress");

    private readonly ItemCatalog catalog = new();
    private readonly MarketService market = new();
    private readonly AutoRetainer autoRetainer = new();
    private readonly InventoryReader reader;
    private readonly History history;
    private readonly HashSet<(uint Container, int Slot, uint Item)> deselected = [];
    private readonly Dictionary<InventoryType, (uint, int)[]> previousOrder = [];

    private Runner? runner;
    private IEnumerator<float>? steps;
    private DateTime nextStep;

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

    public App()
    {
        this.Config = Svc.PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (this.Config.Organize.Groups.Count == 0)
            this.Config.Organize.Groups = OrganizeSettings.DefaultGroups();

        if (this.Config.Upgrade())
            Svc.PluginInterface.SavePluginConfig(this.Config);

        this.reader = new InventoryReader(this.catalog, this.Config);
        this.history = new History(Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "history.json"));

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

    public IReadOnlyDictionary<uint, JobInfo> Jobs { get; private set; } = new Dictionary<uint, JobInfo>();

    public IReadOnlyList<OrganizeSection> Sections { get; private set; } = [];

    public IReadOnlyList<HistoryEntry> History => this.history.Entries;

    History IRunnerHost.History => this.history;

    public RunView? Run { get; private set; }

    public bool CanUndoOrganize => this.previousOrder.Count > 0 && this.runner is null;

    public void Dispose()
    {
        Svc.Framework.Update -= this.OnUpdate;
        Svc.GameInventory.InventoryChanged -= this.OnInventoryChanged;
        Svc.ClientState.Logout -= this.OnLogout;
        Svc.ClientState.TerritoryChanged -= this.OnTerritoryChanged;
        this.EndRun("Plugin unloaded", isError: false, announce: false);
        this.autoRetainer.Dispose();
        this.market.Dispose();
    }

    public void ConfigChanged()
    {
        Svc.PluginInterface.SavePluginConfig(this.Config);
        this.dirty = true;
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
        if (this.Config.PracticeMode)
            return null;

        return action switch
        {
            CleanupAction.Vendor => this.vendorObstacle,
            CleanupAction.Market => this.marketObstacle,
            CleanupAction.Deliver => this.deliverObstacle,
            CleanupAction.Desynth => this.desynthObstacle,
            _ => this.discardObstacle,
        };
    }

    public void Start(CleanupAction action)
    {
        if (!this.IsReady || this.WhyNot(action) is not null)
            return;

        var targets = this.Verdicts.Where(v => v.Action == action && this.IsSelected(v)).ToList();
        if (targets.Count == 0)
            return;

        this.StartRun(action switch
        {
            CleanupAction.Vendor => new VendorRunner(this, targets),
            CleanupAction.Market => new MarketRunner(this, this.Listings),
            CleanupAction.Discard => new DiscardRunner(this, targets),
            CleanupAction.Deliver => new DeliveryRunner(this, targets),
            CleanupAction.Desynth => new DesynthRunner(this, targets),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        });
    }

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
        DesynthSkills = Desynthesis.ReadSkills(this.Jobs),
    };

    private Verdict Evaluate(ItemStack stack, AdvisorContext context) =>
        Advisor.Evaluate(stack, this.market.Get(stack.Def.Id), this.Config.Cleanup, context);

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

    private void PlanListings() =>
        this.Listings = MarketPlanner.Plan(this.Verdicts.Where(this.IsSelected), this.Config.Cleanup.Market);

    /// <summary>Retainers only sell on the home world, so that is the one market whose prices matter.</summary>
    private void RequestPrices(bool force) => this.market.Request(
        Svc.PlayerState.HomeWorld.RowId,
        this.Verdicts.Where(v => v.Stack.Def.Marketable).Select(v => v.Stack.Def.Id),
        force);

    private void OnUpdate(IFramework framework)
    {
        this.IsReady = InventoryReader.IsReady;
        if (!this.IsReady)
        {
            this.EndRun("Logged out", isError: true);
            return;
        }

        this.UpdateObstacles();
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
        this.storeObstacle = busy ?? (StorageAccess.IsRetainerOpen || StorageAccess.IsSaddlebagOpen || GameUi.IsOpen("RetainerList")
            ? null
            : new Obstacle("Open your saddlebag", "Open your saddlebag, a retainer's inventory or a summoning bell first"));
    }

    private void UpdateAutomation()
    {
        var shopOpen = GameUi.IsOpen("Shop");
        if (shopOpen && !this.shopWasOpen && this.Config is { SellWhenVendorOpens: true, PracticeMode: false } && this.runner is null)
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
                this.Start(CleanupAction.Vendor);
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
            this.Run = new RunView(r.Title, status, r.Done, r.Skipped, r.Total, r.Gil, r is { Practice: true, HonorsPracticeMode: true }, isRunning, isError, r.Seals);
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
        this.steps?.Dispose();
        (ended as IDisposable)?.Dispose();
        this.steps = null;
        this.runner = null;
        this.autoRetainer.Resume();
        this.history.Save();
        this.MarkDirty();

        if (announce && ended is not TidyRunner)
            Announce(this.Run!, message ?? ended.Outcome);
        if (message is null && this.Config.OrganizeAfterCleanup && ended is { Practice: false } and (VendorRunner or MarketRunner or DiscardRunner or DeliveryRunner or DesynthRunner))
            this.Organize(stowGear: false);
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
