using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using JunkAway.Core;

namespace JunkAway.UI;

internal enum Page
{
    CleanUp,
    MakeRoom,
    Organize,
    Market,
    Rules,
    History,
    Settings,
}

/// <summary>Content of the main window: navigation on the left, the selected page on the right.</summary>
internal sealed class MainView
{
    private readonly IApp app;
    private readonly Widgets ui;
    private readonly CleanUpPage cleanUp;
    private readonly MakeRoomPage makeRoom;
    private readonly OrganizePage organize;
    private readonly MarketPage market;
    private readonly RulesPage rules;
    private readonly HistoryPage history;
    private readonly SettingsPage settings;

    public MainView(IApp app)
    {
        this.app = app;
        this.ui = new Widgets(app);
        var banner = new RunBanner(app, this.ui);
        this.cleanUp = new CleanUpPage(app, this.ui, banner);
        this.makeRoom = new MakeRoomPage(app, this.ui, banner, this.Begin);
        this.organize = new OrganizePage(app, this.ui);
        this.market = new MarketPage(app, this.ui, banner);
        this.rules = new RulesPage(app, this.ui);
        this.history = new HistoryPage(app, this.ui);
        this.settings = new SettingsPage(app, this.ui, new TestTab(app, this.ui, banner));
    }

    public Page Page { get; set; } = Page.CleanUp;

    /// <summary>Starts a run, or shows what it would do and asks first.</summary>
    public void Begin(CleanupAction action)
    {
        if (this.app.Config.AsksBefore(action))
            this.Page = Page.CleanUp;
        this.cleanUp.Begin(action);
    }

    /// <summary>True while a round waits for the player's consent.</summary>
    public bool IsAsking => this.market.IsAsking;

    public void BeginRound()
    {
        if (this.market.AsksBeforeRound)
            this.Page = Page.Market;
        this.market.BeginRound();
    }

    public void Draw()
    {
        var sidebarWidth = 178 * this.app.Scale;
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Sidebar))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, this.ui.S(12, 14)))
        using (var sidebar = ImRaii.Child("sidebar", new Vector2(sidebarWidth, 0), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (sidebar)
                this.DrawSidebar();
        }

        ImGui.SameLine(0, 0);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, this.ui.S(18, 14));
        using var content = ImRaii.Child("content", Vector2.Zero, false, ImGuiWindowFlags.AlwaysUseWindowPadding);
        if (!content)
            return;

        if (!this.app.IsReady && this.Page is Page.CleanUp or Page.MakeRoom or Page.Organize or Page.Market)
        {
            this.ui.Empty(FontAwesomeIcon.Moon, "No character logged in", "Your inventory shows up here once you are in the game.");
            return;
        }

        switch (this.Page)
        {
            case Page.CleanUp:
                this.cleanUp.Draw();
                break;
            case Page.MakeRoom:
                this.makeRoom.Draw();
                break;
            case Page.Organize:
                this.organize.Draw();
                break;
            case Page.Market:
                this.market.Draw();
                break;
            case Page.Rules:
                this.rules.Draw();
                break;
            case Page.History:
                this.history.Draw();
                break;
            case Page.Settings:
                this.settings.Draw();
                break;
        }
    }

    private void DrawSidebar()
    {
        this.DrawNavigation(Page.CleanUp, FontAwesomeIcon.Coins, "Clean up");
        this.DrawNavigation(Page.MakeRoom, FontAwesomeIcon.BoxOpen, "Make room");
        this.DrawNavigation(Page.Organize, FontAwesomeIcon.ThLarge, "Organize");
        this.DrawNavigation(Page.Market, FontAwesomeIcon.BalanceScale, "Market");
        this.DrawNavigation(Page.Rules, FontAwesomeIcon.Lock, "Locks & rules");
        this.DrawNavigation(Page.History, FontAwesomeIcon.History, "History");
        this.DrawNavigation(Page.Settings, FontAwesomeIcon.Cog, "Settings");

        var practice = this.app.Config.PracticeMode;
        var line = ImGui.GetTextLineHeightWithSpacing();
        var height = (line * (practice ? 6 : 4)) + (18 * this.app.Scale);
        ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), ImGui.GetWindowHeight() - height));
        this.DrawPriceStatus();
        ImGui.Dummy(this.ui.S(0, 2));

        this.ui.Toggle("Practice mode", practice, value =>
        {
            this.app.Config.PracticeMode = value;
            this.app.ConfigChanged();
        }, "While practice mode is on, runs only show what they would do. Organizing, storing and fetching always work, as they cannot lose anything.");
        if (practice)
            Widgets.Wrapped("Nothing is sold or destroyed until you switch this off.", Theme.Vendor);
    }

    private void DrawNavigation(Page page, FontAwesomeIcon icon, string label)
    {
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 34 * this.app.Scale);
        var origin = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton(label, size))
            this.Page = page;

        var active = this.Page == page;
        var draw = ImGui.GetWindowDrawList();
        if (active || ImGui.IsItemHovered())
            draw.AddRectFilled(origin, origin + size, (active ? Theme.PanelHover : Theme.Panel).U32(), 6 * this.app.Scale);

        var color = active ? Theme.Text : Theme.Muted;
        using (this.app.PushIconFont())
        {
            var glyph = icon.ToIconString();
            var glyphSize = ImGui.CalcTextSize(glyph);
            var center = origin + new Vector2(20 * this.app.Scale, size.Y / 2);
            draw.AddText(center - (glyphSize / 2), (active ? Theme.Accent : Theme.Faint).U32(), glyph);
        }

        draw.AddText(origin + new Vector2(38 * this.app.Scale, (size.Y - ImGui.GetTextLineHeight()) / 2), color.U32(), label);
    }

    private void DrawPriceStatus()
    {
        var (text, color) = this.app switch
        {
            { IsReady: false } => ("Not logged in", Theme.Faint),
            { PricesLoading: true } => ("Loading prices...", Theme.Accent),
            { PriceError: not null } => ("Prices unavailable", Theme.Discard),
            _ => ($"{this.app.WorldName} prices", Theme.Muted),
        };

        ImGui.AlignTextToFramePadding();
        Widgets.Text(text, color);
        if (this.app.PriceError is { } error)
            this.ui.Tooltip(error);
        ImGui.SameLine(ImGui.GetContentRegionMax().X - ImGui.GetFrameHeight());
        if (this.ui.IconButton("refresh", FontAwesomeIcon.Sync, "Load current market prices for your home world from Universalis", enabled: this.app is { IsReady: true, PricesLoading: false }))
            this.app.RefreshPrices();
    }
}
