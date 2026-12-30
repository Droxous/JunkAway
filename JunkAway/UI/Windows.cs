using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.UI;

internal sealed class MainWindow : Window
{
    private readonly App app;
    private readonly MainView view;
    private IDisposable? theme;

    public MainWindow(App app)
        : base("JunkAway###JunkAwayMain", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        this.app = app;
        this.view = new MainView(app);
        this.Size = new Vector2(1080, 700);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(1020, 600), MaximumSize = new Vector2(float.MaxValue) };
    }

    public void Open(Page page)
    {
        this.view.Page = page;
        this.IsOpen = true;
        this.BringToFront();
    }

    /// <summary>Starts a run, or shows what it would do and asks first.</summary>
    public void Begin(CleanupAction action)
    {
        if (this.app.Config.AsksBefore(action))
            this.Open(Page.CleanUp);
        this.view.Begin(action);
    }

    public override void PreDraw() => this.theme = Theme.Push(this.app.Scale);

    public override void Draw() => this.view.Draw();

    public override void PostDraw()
    {
        this.theme?.Dispose();
        this.theme = null;
    }
}

/// <summary>Quick actions that sit on top of the vendor and retainer windows.</summary>
internal sealed class OverlayWindow : Window
{
    /// <summary>Game windows the overlay sticks to, and what can be done there.</summary>
    private static readonly (string Name, CleanupAction? Action, bool CanStore)[] Anchors =
    [
        ("Shop", CleanupAction.Vendor, false),
        ("RetainerSellList", CleanupAction.Market, false),
        ("RetainerList", CleanupAction.Market, true),
        ("InventoryRetainer", CleanupAction.Vendor, true),
        ("InventoryRetainerLarge", CleanupAction.Vendor, true),
        (GrandCompany.ListWindow, CleanupAction.Deliver, false),
        (StorageAccess.SaddlebagWindow, null, true),
    ];

    /// <summary>True while a game window is open that JunkAway has something to offer for.</summary>
    public static bool IsAnchorOpen => Anchors.Any(a => GameUi.IsOpen(a.Name));

    private readonly App app;
    private readonly Widgets ui;
    private readonly Action openMain;
    private IDisposable? theme;
    private Vector2 position;
    private CleanupAction? action;
    private bool canStore;

    public OverlayWindow(App app, Action openMain)
        : base(
            "JunkAway###JunkAwayOverlay",
            ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav)
    {
        this.app = app;
        this.ui = new Widgets(app);
        this.openMain = openMain;
        this.IsOpen = true;
        this.RespectCloseHotkey = false;
        this.DisableWindowSounds = true;
    }

    public override unsafe bool DrawConditions()
    {
        if (!this.app.Config.ShowOverlay || !this.app.IsReady)
            return false;

        foreach (var (name, kind, storage) in Anchors)
        {
            var addon = GameUi.Get(name);
            if (addon == null)
                continue;

            // At the very top of the screen, the overlay covers the title bar rather than disappearing.
            this.position = new Vector2(addon->X, Math.Max(addon->Y, ImGui.GetFrameHeight() + (16 * this.app.Scale)));
            this.action = kind;
            this.canStore = storage;
            return true;
        }

        return false;
    }

    public override void PreDraw()
    {
        this.theme = Theme.Push(this.app.Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, this.ui.S(8, 8));

        // The bottom left corner rests on the top edge of the native window.
        ImGui.SetNextWindowPos(ImGui.GetMainViewport().Pos + this.position, ImGuiCond.Always, new Vector2(0, 1));
    }

    public override void Draw()
    {
        if (this.app.Run is { IsRunning: true } run)
        {
            ImGui.AlignTextToFramePadding();
            Widgets.Text($"{run.Title}: {run.Done + run.Skipped} of {run.Total}", Theme.Accent);
            ImGui.SameLine();
            if (this.ui.Button("stop", FontAwesomeIcon.Stop, "Stop", Theme.Discard))
                this.app.StopRun();
            return;
        }

        if (this.action is { } main)
        {
            this.DrawAction(main);
            ImGui.SameLine();
        }

        if (this.canStore)
        {
            if (this.ui.Button("store", FontAwesomeIcon.BoxOpen, "Store duplicates", Theme.Accent, this.app.WhyNotStore is null))
                this.app.StoreDuplicates();
            this.ui.Tooltip("Moves items from your bags onto the stacks that are already stored here");
            ImGui.SameLine();
        }

        if (this.ui.IconButton("open", FontAwesomeIcon.List, "Review the list"))
            this.openMain();
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar();
        this.theme?.Dispose();
        this.theme = null;
    }

    private void DrawAction(CleanupAction main)
    {
        var isMarket = main == CleanupAction.Market;
        var count = isMarket ? this.app.Listings.Count : this.app.Verdicts.Count(v => v.Action == main && this.app.IsSelected(v));
        var label = main switch
        {
            CleanupAction.Market => $"List {count} on market",
            CleanupAction.Deliver => $"Deliver {count} for seals",
            _ => $"Sell {count} stacks",
        };
        var review = this.app.Config.AsksBefore(main);
        var obstacle = this.app.WhyNot(main);
        if (this.app.Config.PracticeMode)
            label += " (practice)";

        if (this.ui.Button("run", FontAwesomeIcon.Play, label, Theme.ForAction(main), count > 0 && obstacle is null, filled: count > 0))
        {
            if (review)
                this.openMain();
            else
                this.app.Start(main);
        }

        if (obstacle is not null || review)
            this.ui.Tooltip(obstacle?.Detail ?? "Opens JunkAway so you can review the list first");
        if (isMarket)
        {
            ImGui.SameLine();
            if (this.ui.Button("update", FontAwesomeIcon.Tags, "Update prices", Theme.Market, this.app.WhyNotUpdatePrices is null))
                this.app.UpdatePrices();
            this.ui.Tooltip("Adjusts everything that is already for sale to the current market");
        }
    }
}
