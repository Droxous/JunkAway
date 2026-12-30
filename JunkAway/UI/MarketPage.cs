using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using JunkAway.Core;

namespace JunkAway.UI;

/// <summary>What the retainers have for sale, what has really been sold, and one button for everything they are good for.</summary>
internal sealed class MarketPage(IApp app, Widgets ui, RunBanner banner)
{
    private const int ShownSwaps = 3;

    private bool confirming;

    /// <summary>Practice is harmless, and new prices alone have never been asked about.</summary>
    public bool AsksBeforeRound => app.Config.Round is { List: true } or { Sell: true } && app.Config.AsksBefore(CleanupAction.Vendor);

    public bool IsAsking => this.confirming;

    public void BeginRound()
    {
        if (this.AsksBeforeRound)
            this.confirming = true;
        else
            app.StartRound();
    }

    public void Draw()
    {
        this.DrawRound();
        banner.Draw();
        this.DrawSwaps();
        this.DrawConfirmation();

        var mine = app.Ledger.Retainers.Values.Where(r => r.Owner == app.Character).ToList();
        var sales = app.Ledger.Sales.Where(s => s.Owner == app.Character).ToList();
        this.DrawTotals(mine, sales);

        using var tabs = ImRaii.TabBar("market");
        if (!tabs)
            return;

        using (var tab = ImRaii.TabItem($"For sale ({mine.Sum(r => r.Items.Count)})###for sale"))
        {
            if (tab)
                this.DrawListings(mine);
        }

        using (var tab = ImRaii.TabItem($"Sold ({sales.Count})###sold"))
        {
            if (tab)
                this.DrawSales(sales);
        }
    }

    private int JunkCount => app.Verdicts.Count(v => v.Action == CleanupAction.Vendor && app.IsSelected(v));

    private void DrawRound()
    {
        using var background = ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Panel);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(14, 12));
        var height = (ImGui.GetTextLineHeightWithSpacing() * 2) + ImGui.GetFrameHeight() + (22 * app.Scale);
        using var panel = ImRaii.Child("round", new Vector2(0, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar);
        if (!panel)
            return;

        var buttonWidth = 210 * app.Scale;
        ui.Icon(FontAwesomeIcon.Bell, Theme.Accent);
        ImGui.SameLine();
        ImGui.Text("Retainer round");
        ImGui.SameLine(ImGui.GetContentRegionMax().X - buttonWidth);
        var start = ImGui.GetCursorPos();
        if (app.WhyNotRound is { } obstacle)
            ui.Notice(FontAwesomeIcon.InfoCircle, obstacle.Short, obstacle.Detail, buttonWidth);
        else if (ui.Button("start", FontAwesomeIcon.Play, app.Config.PracticeMode ? "Start (practice)" : "Start the round", Theme.Accent, width: buttonWidth, filled: true))
            this.BeginRound();
        ImGui.SetCursorPos(new Vector2(ImGui.GetStyle().WindowPadding.X, start.Y + ImGui.GetTextLineHeightWithSpacing()));
        Widgets.Text("Visits each of your retainers once and does all of this on the way:", Theme.Muted);

        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (6 * app.Scale));
        var parts = app.Config.Round;
        var listings = app.Listings.Count;
        var junk = this.JunkCount;
        this.Part("Update prices", parts.UpdatePrices, v => parts.UpdatePrices = v, "Adjusts everything that is already for sale to the current market.");
        ImGui.SameLine(0, 22 * app.Scale);
        this.Part($"List {listings} new", parts.List, v => parts.List = v, "Puts what is ticked for the market up for sale, for as long as there are free slots.");
        ImGui.SameLine(0, 22 * app.Scale);
        this.Part($"Sell {junk} junk", parts.Sell, v => parts.Sell = v, "Retainers buy at the same price as vendors, but keep the gil until you collect it.");
        ImGui.SameLine(0, 22 * app.Scale);
        this.Part("Store duplicates", parts.Store, v => parts.Store = v, "Adds to the stacks that your retainers already have. Left out in practice mode.");
    }

    private void Part(string label, bool value, Action<bool> set, string help) => ui.Toggle(label, value, v =>
    {
        set(v);
        app.ConfigChanged();
    }, help);

    private void DrawSwaps()
    {
        if (app.Swaps.Count == 0)
            return;

        ui.SectionTitle("Worth swapping", "All market slots are taken. These listings are the least likely to bring anything, and something better is waiting in your bags.");
        foreach (var swap in app.Swaps.Take(ShownSwaps))
        {
            ui.Icon(FontAwesomeIcon.ExchangeAlt, Theme.Accent);
            ImGui.SameLine();
            Widgets.Text($"{swap.Retainer}: take back", Theme.Muted);
            ImGui.SameLine();
            this.DrawName(swap.Out.ItemId, swap.Out.IsHq, swap.Out.Quantity);
            ImGui.SameLine();
            Widgets.Text("and list", Theme.Muted);
            ImGui.SameLine();
            ui.ItemName(swap.In.Stack.Def, swap.In.Stack.IsHq, swap.In.Quantity);
            ImGui.SameLine();
            Widgets.Text($"+{Widgets.ShortGil(swap.Gain)}", Theme.Market);
            ui.Tooltip("Expected difference within a week, going by how often both are sold. JunkAway never takes anything off the market on its own.");
        }

        if (app.Swaps.Count > ShownSwaps)
            Widgets.Text($"and {app.Swaps.Count - ShownSwaps} more", Theme.Faint);
    }

    private void DrawName(uint itemId, bool hq, int quantity)
    {
        if (app.FindItem(itemId) is { } def)
            ui.ItemName(def, hq, quantity);
        else
            Widgets.Text($"Unknown item {itemId}", Theme.Faint);
    }

    private long Payout(int unitPrice, int quantity) => PriceAdvisor.Net(unitPrice, quantity, app.Config.Cleanup.Market);

    private void DrawTotals(List<RetainerListings> mine, List<Sale> sales)
    {
        var now = DateTime.UtcNow;
        long Since(int days) => sales.Where(s => now - s.Until < TimeSpan.FromDays(days)).Sum(s => this.Payout(s.UnitPrice, s.Quantity));
        ImGui.Dummy(ui.S(0, 2));
        ui.Total("Sold in 7 days", Widgets.Gil(Since(7)), Theme.Market);
        ImGui.SameLine(0, 44 * app.Scale);
        ui.Total("Sold in 30 days", Widgets.Gil(Since(30)), Theme.Market);
        ImGui.SameLine(0, 44 * app.Scale);
        ui.Total("For sale now", Widgets.Gil(mine.Sum(r => r.Items.Sum(i => this.Payout(i.UnitPrice, i.Quantity)))), Theme.Text);
        if (app.FreeMarketSlots is { } free)
        {
            ImGui.SameLine(0, 44 * app.Scale);
            ui.Total("Free market slots", $"{free}", free > 0 ? Theme.Text : Theme.Vendor);
        }
    }

    private void DrawListings(List<RetainerListings> retainers)
    {
        var rows = retainers.SelectMany(r => r.Items.Select(item => (Retainer: r, Item: item))).OrderBy(r => r.Item.Since).ToList();
        if (rows.Count == 0)
        {
            ui.Empty(FontAwesomeIcon.BalanceScale, "Nothing seen yet", "Open the sales list of a retainer, and what is for sale shows up here.");
            return;
        }

        using var table = this.BeginTable("listings", "Retainer", "Price each", "For sale since");
        if (!table)
            return;

        var now = DateTime.UtcNow;
        foreach (var (retainer, item) in rows)
        {
            this.DrawItemCell(item.ItemId, item.IsHq, item.Quantity);
            ImGui.TableNextColumn();
            Widgets.Text(retainer.Name, Theme.Muted);
            ui.Tooltip($"Last looked at {retainer.SeenAt.ToLocalTime():g}");
            ImGui.TableNextColumn();
            ImGui.Text($"{item.UnitPrice:N0}");
            ImGui.TableNextColumn();
            var days = (int)(now - item.Since).TotalDays;
            Widgets.Text(days switch { 0 => "Today", 1 => "Yesterday", _ => $"{days} days" }, days >= 14 ? Theme.Discard : days >= 7 ? Theme.Vendor : Theme.Muted);
        }
    }

    private void DrawSales(List<Sale> sales)
    {
        if (sales.Count == 0)
        {
            ui.Empty(FontAwesomeIcon.Coins, "No sales yet", "Whatever is gone when you look at a retainer's sales list again has been sold.");
            return;
        }

        using var table = this.BeginTable("sales", "Retainer", "Received", "Sold");
        if (!table)
            return;

        for (var i = sales.Count - 1; i >= 0; i--)
        {
            var sale = sales[i];
            this.DrawItemCell(sale.ItemId, sale.IsHq, sale.Quantity);
            ImGui.TableNextColumn();
            Widgets.Text(sale.Retainer, Theme.Muted);
            ImGui.TableNextColumn();
            Widgets.Text($"{this.Payout(sale.UnitPrice, sale.Quantity):N0}", Theme.Market);
            ui.Tooltip("After tax, at the price it was last seen for");
            ImGui.TableNextColumn();
            var (from, until) = (sale.From.ToLocalTime(), sale.Until.ToLocalTime());
            Widgets.Text(from.Date == until.Date ? $"{until:d}" : $"by {until:d}", Theme.Muted);
            ui.Tooltip($"Between {from:g} and {until:g}, when you looked at the list again");
        }
    }

    private ImRaii.TableDisposable BeginTable(string id, params string[] columns)
    {
        var table = ImRaii.Table(id, columns.Length + 1, ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX, ImGui.GetContentRegionAvail());
        if (!table)
            return table;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
        foreach (var column in columns)
            ImGui.TableSetupColumn(column, ImGuiTableColumnFlags.WidthFixed, 130 * app.Scale);
        ImGui.TableHeadersRow();
        return table;
    }

    private void DrawItemCell(uint itemId, bool hq, int quantity)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        var size = ImGui.GetTextLineHeight();
        var origin = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(size));
        if (app.FindItem(itemId) is { } def)
            app.DrawIcon(def.IconId, hq, origin, origin + new Vector2(size), 1);
        ImGui.SameLine();
        this.DrawName(itemId, hq, quantity);
    }

    private void DrawConfirmation()
    {
        const string title = "Start the round?";
        if (!this.confirming)
            return;

        if (!ImGui.IsPopupOpen(title))
            ImGui.OpenPopup(title);

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(18, 16));
        ImGui.SetNextWindowPos(ImGui.GetWindowPos() + (ImGui.GetWindowSize() / 2), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        using var popup = ImRaii.PopupModal(title, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoTitleBar);
        if (!popup)
            return;

        var parts = app.Config.Round;
        ui.Heading("Visit all of your retainers?");
        if (parts.UpdatePrices)
            Widgets.Text("Update the prices of everything that is for sale", Theme.Text);
        if (parts.List)
            Widgets.Text($"Put {app.Listings.Count} new listings up for sale", Theme.Market);
        if (parts.Sell)
            Widgets.Text($"Sell {this.JunkCount} stacks of junk for {Widgets.Gil(app.Verdicts.Where(v => v.Action == CleanupAction.Vendor && app.IsSelected(v)).Sum(v => v.Value))}. This cannot be undone.", Theme.Vendor);
        if (parts.Store)
            Widgets.Text("Add duplicates to what your retainers have in store", Theme.Accent);
        Widgets.Text("What exactly is on the clean-up page. Please do not use the retainer windows until it is done.", Theme.Muted);

        var width = 200 * app.Scale;
        if (app.WhyNotRound is { } obstacle)
        {
            ui.Notice(FontAwesomeIcon.InfoCircle, obstacle.Short, obstacle.Detail, width);
        }
        else if (ui.Button("confirm", FontAwesomeIcon.Check, "Go ahead", Theme.Accent, width: width, filled: true))
        {
            app.StartRound();
            this.confirming = false;
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ui.Button("cancel", FontAwesomeIcon.Times, "Cancel", Theme.Muted, width: width))
        {
            this.confirming = false;
            ImGui.CloseCurrentPopup();
        }
    }
}
