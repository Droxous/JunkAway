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
    private static readonly (string Name, CleanupAction Action)[] Anchors =
    [
        ("Shop", CleanupAction.Vendor),
        ("RetainerSellList", CleanupAction.Market),
        ("RetainerList", CleanupAction.Market),
        ("InventoryRetainer", CleanupAction.Vendor),
        ("InventoryRetainerLarge", CleanupAction.Vendor),
    ];

    private readonly App app;
    private readonly Widgets ui;
    private readonly Action openMain;
    private IDisposable? theme;
    private Vector2 position;
    private CleanupAction action;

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

        foreach (var (name, kind) in Anchors)
        {
            var addon = GameUi.Get(name);
            if (addon == null)
                continue;
            this.position = new Vector2(addon->X, addon->Y);
            this.action = kind;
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

        var isMarket = this.action == CleanupAction.Market;
        var count = isMarket ? this.app.Listings.Count : this.app.Verdicts.Count(v => v.Action == CleanupAction.Vendor && this.app.IsSelected(v));
        var label = isMarket ? $"List {count} on market" : $"Sell {count} stacks";
        if (this.app.Config.PracticeMode)
            label += " (practice)";

        if (this.ui.Button("run", FontAwesomeIcon.Play, label, Theme.ForAction(this.action), count > 0 && this.app.WhyNot(this.action) is null, filled: count > 0))
        {
            if (this.app.Config is { ConfirmRuns: true, PracticeMode: false })
                this.openMain();
            else
                this.app.Start(this.action);
        }

        if (this.app.Config is { ConfirmRuns: true, PracticeMode: false })
            this.ui.Tooltip("Opens JunkAway so you can review the list first");
        if (isMarket)
        {
            ImGui.SameLine();
            if (this.ui.Button("update", FontAwesomeIcon.Tags, "Update prices", Theme.Market, this.app.WhyNotUpdatePrices is null))
                this.app.UpdatePrices();
            this.ui.Tooltip("Adjusts everything that is already for sale to the current market");
        }

        ImGui.SameLine();
        if (this.ui.IconButton("open", FontAwesomeIcon.List, "Review the list"))
            this.openMain();
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar();
        this.theme?.Dispose();
        this.theme = null;
    }
}
