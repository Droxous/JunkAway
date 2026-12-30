using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using JunkAway.Core;

namespace JunkAway.UI;

/// <summary>Every item with its verdict, and the buttons that act on them.</summary>
internal sealed class CleanUpPage(IApp app, Widgets ui)
{
    private enum Filter
    {
        All,
        Vendor,
        Market,
        Discard,
        Seals,
        Desynth,
        Protected,
        Kept,
    }

    private enum Column
    {
        Item,
        Verdict,
        Vendor,
        Market,
    }

    private readonly Dictionary<Filter, int> counts = [];
    private Filter filter = Filter.All;
    private string search = string.Empty;
    private CleanupAction? confirming;

    public void Draw()
    {
        this.DrawCards();
        ImGui.Dummy(ui.S(0, 2));
        if (app.Run is { } run)
            this.DrawRun(run);
        this.DrawToolbar();
        this.DrawTable();
        this.DrawConfirmation();
    }

    private static Filter FilterOf(Verdict verdict) => verdict.Action switch
    {
        CleanupAction.Vendor => Filter.Vendor,
        CleanupAction.Market => Filter.Market,
        CleanupAction.Discard => Filter.Discard,
        CleanupAction.Deliver => Filter.Seals,
        CleanupAction.Desynth => Filter.Desynth,
        _ => verdict.Protections.Count > 0 ? Filter.Protected : Filter.Kept,
    };

    private static Vector4 ColorOf(Verdict verdict) =>
        verdict.Action == CleanupAction.Keep && verdict.Protections.Count > 0 ? Theme.Locked : Theme.ForAction(verdict.Action);

    private static string LabelOf(Verdict verdict) => verdict.Action switch
    {
        CleanupAction.Vendor => "Vendor",
        CleanupAction.Market => "Market",
        CleanupAction.Discard => "Discard",
        CleanupAction.Deliver => "Seals",
        CleanupAction.Desynth => "Desynthesize",
        _ when verdict.Protections.Any(p => p.Kind == ProtectionKind.Locked) => "Locked",
        _ when verdict.Protections.Count > 0 => "Protected",
        _ => "Keep",
    };

    private void DrawCards()
    {
        var spacing = 12 * app.Scale;
        var available = ImGui.GetContentRegionAvail().X;
        var width = (available - (spacing * 2)) / 3;
        this.DrawCard(CleanupAction.Vendor, FontAwesomeIcon.Store, "Sell to vendor", width);
        ImGui.SameLine(0, spacing);
        this.DrawCard(CleanupAction.Market, FontAwesomeIcon.BalanceScale, "List on market", width);
        ImGui.SameLine(0, spacing);
        this.DrawCard(CleanupAction.Discard, FontAwesomeIcon.TrashAlt, "Discard", width);

        // Only for gear, and not everyone uses them, so these stay away until there is something to do.
        var extras = new[] { CleanupAction.Deliver, CleanupAction.Desynth }.Where(a => app.Verdicts.Any(v => v.Action == a)).ToList();
        for (var i = 0; i < extras.Count; i++)
        {
            if (i > 0)
                ImGui.SameLine(0, spacing);
            this.DrawStrip(extras[i], (available - (spacing * (extras.Count - 1))) / extras.Count);
        }
    }

    private void DrawStrip(CleanupAction action, float width)
    {
        var color = Theme.ForAction(action);
        var isDelivery = action == CleanupAction.Deliver;
        var selected = app.Verdicts.Where(v => v.Action == action && app.IsSelected(v)).ToList();
        var obstacle = app.WhyNot(action);

        using var id = ImRaii.PushId((int)action);
        using var background = ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Panel);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(14, 8));
        var height = ImGui.GetFrameHeight() + (16 * app.Scale);
        using var strip = ImRaii.Child("strip", new Vector2(width, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar);
        if (!strip)
            return;

        ImGui.AlignTextToFramePadding();
        ui.Icon(isDelivery ? FontAwesomeIcon.Medal : FontAwesomeIcon.Recycle, color);

        // The amount says enough when there is little room.
        if (!isDelivery || width > 480 * app.Scale)
        {
            ImGui.SameLine();
            Widgets.Text(isDelivery ? "Grand Company" : "Desynthesis", Theme.Muted);
        }

        if (isDelivery)
        {
            ImGui.SameLine();
            Widgets.Text($"{selected.Sum(v => v.Value):N0} seals", selected.Count > 0 ? Theme.Text : Theme.Faint);
        }

        var buttonWidth = 160 * app.Scale;
        ImGui.SameLine(ImGui.GetContentRegionMax().X - buttonWidth);
        if (selected.Count == 0)
        {
            ui.Notice(FontAwesomeIcon.Check, "Nothing ticked", "Tick gear in the list below to include it.", buttonWidth);
            return;
        }

        if (obstacle is not null)
        {
            ui.Notice(FontAwesomeIcon.InfoCircle, obstacle.Short, obstacle.Detail, buttonWidth);
            return;
        }

        if (ui.Button("start", FontAwesomeIcon.Play, isDelivery ? $"Deliver {selected.Count}" : $"Desynth {selected.Count}", color, width: buttonWidth, filled: true))
            this.Begin(action);
        ui.Tooltip(isDelivery ? "Hand gear in to your Grand Company for seals" : "Break gear down for materials");
    }

    /// <summary>Starts a run, or asks first where that is due.</summary>
    public void Begin(CleanupAction action)
    {
        if (app.Config.AsksBefore(action))
            this.confirming = action;
        else
            app.Start(action);
    }

    private void DrawCard(CleanupAction action, FontAwesomeIcon icon, string title, float width)
    {
        var color = Theme.ForAction(action);
        var selected = app.Verdicts.Where(v => v.Action == action && app.IsSelected(v)).ToList();
        var count = action == CleanupAction.Market ? app.Listings.Count : selected.Count;
        var value = action switch
        {
            CleanupAction.Market => app.Listings.Sum(l => PriceAdvisor.Net(l.UnitPrice, l.Quantity, app.Config.Cleanup.Market)),
            _ => selected.Sum(v => v.Value),
        };

        using var id = ImRaii.PushId((int)action);
        using var background = ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Panel);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(14, 12));
        var height = (ImGui.GetTextLineHeightWithSpacing() * 3.3f) + ImGui.GetFrameHeight() + (22 * app.Scale);
        using var card = ImRaii.Child("card", new Vector2(width, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar);
        if (!card)
            return;

        ui.Icon(icon, color);
        ImGui.SameLine();
        Widgets.Text(title, Theme.Muted);

        ImGui.SetWindowFontScale(1.45f);
        Widgets.Text(action == CleanupAction.Discard ? $"{count} {(count == 1 ? "item" : "items")}" : Widgets.Gil(value), count > 0 ? Theme.Text : Theme.Faint);
        ImGui.SetWindowFontScale(1f);

        var obstacle = app.WhyNot(action);
        Widgets.Text(
            count == 0 ? this.NothingToDo(action) : action switch
            {
                _ when obstacle is not null => $"{count} {Noun(action, count)} waiting",
                _ when app.Config.PracticeMode => "Practice run, nothing is touched",
                CleanupAction.Market => "After tax, if everything sells",
                CleanupAction.Discard => "Cannot be undone",
                _ => "Ready",
            },
            Theme.Faint);

        var label = action switch
        {
            CleanupAction.Vendor => $"Sell {count} {Noun(action, count)}",
            CleanupAction.Market => $"Create {count} {Noun(action, count)}",
            _ => $"Discard {count}",
        };
        ImGui.SetCursorPosY(height - ImGui.GetFrameHeight() - (12 * app.Scale));
        var buttonWidth = ImGui.GetContentRegionAvail().X;
        if (action == CleanupAction.Market)
        {
            var updateObstacle = app.WhyNotUpdatePrices;
            var updateWidth = ImGui.GetFrameHeight() + (6 * app.Scale);
            buttonWidth -= updateWidth + ImGui.GetStyle().ItemSpacing.X;
            var start = ImGui.GetCursorPos();
            ImGui.SetCursorPosX(start.X + buttonWidth + ImGui.GetStyle().ItemSpacing.X);
            if (ui.Button("update", FontAwesomeIcon.Tags, string.Empty, color, updateObstacle is null, updateWidth))
                app.UpdatePrices();
            ui.Tooltip("Update the prices of everything your retainers already have for sale"
                + (updateObstacle is null ? app.Config.PracticeMode ? ". Practice mode only shows what would change." : "." : $"\n\n{updateObstacle}"));
            ImGui.SetCursorPos(start);
        }

        if (count == 0)
        {
            ui.Notice(
                FontAwesomeIcon.Check,
                action switch
                {
                    CleanupAction.Vendor => "Nothing to sell",
                    CleanupAction.Market => "Nothing to list",
                    _ => "Nothing to discard",
                },
                action == CleanupAction.Discard
                    ? "Only items that neither vendors nor players buy are discarded on their own, and only for the types you switch on in the settings under \"What to sell\". You can also choose \"Always discard\" in the menu of an item."
                    : "What may be sold is up to the settings under \"What to sell\" and to your own rules.",
                buttonWidth);
        }
        else if (obstacle is not null)
        {
            ui.Notice(FontAwesomeIcon.InfoCircle, obstacle.Short, obstacle.Detail, buttonWidth);
        }
        else if (ui.Button("start", FontAwesomeIcon.Play, label, color, width: buttonWidth, filled: true))
        {
            this.Begin(action);
        }
    }

    private static string Noun(CleanupAction action, int count) => (action, count) switch
    {
        (CleanupAction.Market, 1) => "listing",
        (CleanupAction.Market, _) => "listings",
        (_, 1) => "stack",
        _ => "stacks",
    };

    private string NothingToDo(CleanupAction action) => action switch
    {
        CleanupAction.Vendor => "No junk for vendors",
        CleanupAction.Market => "Nothing worth listing",
        _ when !Enum.GetValues<ItemKind>().Any(kind => app.Config.Cleanup.PolicyFor(kind).Discard) => "Switched off for all types",
        _ => "Nothing worthless found",
    };

    private void DrawRun(RunView run)
    {
        var color = run.IsError ? Theme.Discard : run.IsRunning ? Theme.Accent : Theme.Market;
        using var background = ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Panel);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(14, 10));
        var height = ImGui.GetFrameHeight() + (32 * app.Scale);
        using (var banner = ImRaii.Child("run", new Vector2(0, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar))
        {
            if (banner)
            {
                ImGui.AlignTextToFramePadding();
                Widgets.Text(run.Practice ? $"{run.Title} (practice)" : run.Title, color);
                ImGui.SameLine();
                var summary = $"{run.Done} of {run.Total}";
                if (run.Skipped > 0)
                    summary += $", {run.Skipped} skipped";
                if (run.Gil > 0)
                    summary += $", {Widgets.Gil(run.Gil)}";
                if (run.Seals > 0)
                    summary += $", {run.Seals:N0} seals";
                Widgets.Text(summary, Theme.Text);
                ImGui.SameLine();

                // Long messages end before the button and are complete in the tooltip.
                var buttonLabel = run.IsRunning ? "Stop" : "Dismiss";
                var buttonWidth = 100 * app.Scale;
                var origin = ImGui.GetCursorScreenPos();
                var room = ImGui.GetContentRegionAvail().X - buttonWidth - (12 * app.Scale);
                ImGui.PushClipRect(origin, origin + new Vector2(Math.Max(0, room), ImGui.GetFrameHeight()), true);
                Widgets.Text(run.Status, Theme.Muted);
                ImGui.PopClipRect();
                if (ImGui.CalcTextSize(run.Status).X > room)
                    ui.Tooltip(run.Status);

                ImGui.SameLine(ImGui.GetContentRegionMax().X - buttonWidth);
                if (ui.Button("stop", run.IsRunning ? FontAwesomeIcon.Stop : FontAwesomeIcon.Check, buttonLabel, run.IsRunning ? Theme.Discard : null, width: buttonWidth))
                {
                    if (run.IsRunning)
                        app.StopRun();
                    else
                        app.DismissRun();
                }

                ui.ProgressBar(run.Total == 0 ? 1 : (run.Done + run.Skipped) / (float)run.Total, color, 4);
            }
        }
    }

    private void DrawToolbar()
    {
        this.counts.Clear();
        foreach (var verdict in app.Verdicts)
        {
            var key = FilterOf(verdict);
            this.counts[key] = this.counts.GetValueOrDefault(key) + 1;
        }

        ImGui.SetNextItemWidth(190 * app.Scale);
        ImGui.InputTextWithHint("##search", "Search items", ref this.search, 64);

        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ui.S(4, 8));
        (Filter Filter, Vector4 Color)[] chips =
        [
            (Filter.All, Theme.Accent), (Filter.Vendor, Theme.Vendor), (Filter.Market, Theme.Market),
            (Filter.Discard, Theme.Discard), (Filter.Seals, Theme.Deliver), (Filter.Desynth, Theme.Desynth), (Filter.Protected, Theme.Locked), (Filter.Kept, Theme.Keep),
        ];
        foreach (var (option, color) in chips)
        {
            var count = option == Filter.All ? app.Verdicts.Count : this.counts.GetValueOrDefault(option);
            if (count == 0 && this.filter != option && option != Filter.All)
                continue;

            // Continue on the same line as long as there is room.
            ImGui.SameLine();
            if (ImGui.GetContentRegionAvail().X < ui.ChipWidth(option.ToString(), count))
                ImGui.NewLine();
            if (ui.Chip(option.ToString(), count, this.filter == option, color))
                this.filter = option;
        }
    }

    private void DrawTable()
    {
        var rows = app.Verdicts
            .Where(v => this.filter == Filter.All || FilterOf(v) == this.filter)
            .Where(v => this.search.Length == 0 || v.Stack.Def.Name.Contains(this.search, StringComparison.CurrentCultureIgnoreCase))
            .ToList();
        if (rows.Count == 0)
        {
            ui.Empty(FontAwesomeIcon.BoxOpen, "Nothing here", this.search.Length > 0 ? "No item matches your search." : "No item falls into this group.");
            return;
        }

        const ImGuiTableFlags flags = ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.Sortable | ImGuiTableFlags.PadOuterX;
        using var table = ImRaii.Table("items", 6, flags, ImGui.GetContentRegionAvail());
        if (!table)
            return;

        const ImGuiTableColumnFlags fixedWidth = ImGuiTableColumnFlags.WidthFixed;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("", fixedWidth | ImGuiTableColumnFlags.NoSort, 24 * app.Scale, uint.MaxValue);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 1.15f, (uint)Column.Item);
        ImGui.TableSetupColumn("What happens", ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.DefaultSort, 1.35f, (uint)Column.Verdict);
        ImGui.TableSetupColumn("Vendor", fixedWidth | ImGuiTableColumnFlags.PreferSortDescending, 74 * app.Scale, (uint)Column.Vendor);
        ImGui.TableSetupColumn("Market", fixedWidth | ImGuiTableColumnFlags.PreferSortDescending, 74 * app.Scale, (uint)Column.Market);
        ImGui.TableSetupColumn("", fixedWidth | ImGuiTableColumnFlags.NoSort, 66 * app.Scale, uint.MaxValue);
        this.DrawHeader(rows);
        Sort(rows);

        // Rows have a fixed height, so only the visible ones need to be drawn.
        var rowHeight = 40 * app.Scale;
        var clipper = ImGui.ImGuiListClipper();
        clipper.Begin(rows.Count, rowHeight + (ImGui.GetStyle().CellPadding.Y * 2));
        while (clipper.Step())
        {
            for (var i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
                this.DrawRow(rows[i], rowHeight);
        }

        clipper.End();
        clipper.Destroy();
    }

    private void DrawHeader(List<Verdict> rows)
    {
        ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
        ImGui.TableNextColumn();
        var actionable = rows.Where(v => v.Action != CleanupAction.Keep).ToList();
        if (actionable.Count > 0)
        {
            var all = actionable.All(app.IsSelected);
            using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, ui.S(3, 1)))
            {
                if (ImGui.Checkbox("##all", ref all))
                    app.SetSelected(actionable, all);
            }

            ui.Tooltip("Tick or untick everything shown below");
        }

        for (var column = 1; column < ImGui.TableGetColumnCount(); column++)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader(ImGui.TableGetColumnName(column));
        }
    }

    private static void Sort(List<Verdict> rows)
    {
        var specs = ImGui.TableGetSortSpecs();
        var column = specs.SpecsCount > 0 ? (Column)specs.Specs.ColumnUserID : Column.Verdict;
        var descending = specs.SpecsCount > 0 && specs.Specs.SortDirection == ImGuiSortDirection.Descending;

        var sorted = column switch
        {
            Column.Item => rows.OrderBy(v => v.Stack.Def.Name, StringComparer.CurrentCulture),
            Column.Vendor => rows.OrderBy(v => v.VendorTotal),
            Column.Market => rows.OrderBy(v => v.MarketTotal ?? -1),
            _ => rows.OrderBy(v => (int)FilterOf(v)).ThenByDescending(v => v.Value),
        };
        var result = sorted.ThenBy(v => v.Stack.Def.Name, StringComparer.CurrentCulture).ThenBy(v => v.Stack.Container).ThenBy(v => v.Stack.Slot).ToList();
        if (descending)
            result.Reverse();
        rows.Clear();
        rows.AddRange(result);
    }

    private void DrawRow(Verdict verdict, float height)
    {
        var stack = verdict.Stack;
        using var id = ImRaii.PushId($"{stack.Container}/{stack.Slot}");
        ImGui.TableNextRow(ImGuiTableRowFlags.None, height);

        var twoLines = ImGui.GetTextLineHeight() * 2;
        var spacing = ImGui.GetStyle().ItemSpacing;
        using var tight = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(spacing.X, 0));

        void CenterVertically(float contentHeight) => ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Math.Max(0, (height - contentHeight) / 2));

        ImGui.TableNextColumn();
        if (verdict.Action != CleanupAction.Keep)
        {
            using var small = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, ui.S(3, 3));
            CenterVertically(ImGui.GetFrameHeight());
            var selected = app.IsSelected(verdict);
            if (ImGui.Checkbox("##selected", ref selected))
                app.SetSelected([verdict], selected);
            ui.Tooltip("Untick to leave this stack out of the next run");
        }

        ImGui.TableNextColumn();
        var iconSize = 34 * app.Scale;
        CenterVertically(iconSize);
        ui.ItemIcon(stack, iconSize);
        var hovered = ImGui.IsItemHovered();
        ImGui.SameLine(0, 10 * app.Scale);
        using (ImRaii.Group())
        {
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ((iconSize - twoLines) / 2));
            ui.ItemName(stack.Def, stack.IsHq, stack.Quantity);
            Widgets.Text(stack.Def.IsGear ? $"Item level {stack.Def.ItemLevel}, {stack.Def.UiCategoryName}" : stack.Def.UiCategoryName, Theme.Faint);
        }

        hovered |= ImGui.IsItemHovered();

        ImGui.TableNextColumn();
        var pillHeight = ImGui.GetTextLineHeight() + (4 * app.Scale);
        CenterVertically(pillHeight + ImGui.GetTextLineHeight() + (2 * app.Scale));
        ui.Pill(LabelOf(verdict), ColorOf(verdict));
        hovered |= ImGui.IsItemHovered();
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (2 * app.Scale));
        Widgets.Text(verdict.Reason, Theme.Muted);
        hovered |= ImGui.IsItemHovered();

        ImGui.TableNextColumn();
        CenterVertically(ImGui.GetTextLineHeight());
        this.DrawAmount(verdict.VendorTotal, verdict.Action == CleanupAction.Vendor ? Theme.Vendor : Theme.Muted);
        ImGui.TableNextColumn();
        CenterVertically(ImGui.GetTextLineHeight());
        this.DrawAmount(verdict.MarketTotal ?? 0, verdict.Action == CleanupAction.Market ? Theme.Market : Theme.Muted);

        ImGui.TableNextColumn();
        CenterVertically(ImGui.GetFrameHeight());
        this.DrawRowActions(verdict);

        if (hovered)
            this.DrawDetails(verdict);
    }

    private void DrawAmount(long amount, Vector4 color)
    {
        var text = amount > 0 ? Widgets.ShortGil(amount) : "-";
        var offset = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, offset));
        Widgets.Text(text, amount > 0 ? color : Theme.Faint);
    }

    private void DrawRowActions(Verdict verdict)
    {
        var def = verdict.Stack.Def;
        var hq = verdict.Stack.IsHq;
        var locked = verdict.Rule?.Action == RuleAction.Lock;
        if (ui.IconButton(
                "lock",
                locked ? FontAwesomeIcon.Lock : FontAwesomeIcon.LockOpen,
                locked ? "Unlock" : "Lock, so it always stays with you",
                locked ? Theme.Locked : null))
            app.SetRule(def.Id, hq, locked ? null : RuleAction.Lock);

        ImGui.SameLine(0, 0);
        if (ui.IconButton("more", FontAwesomeIcon.EllipsisV, "Always do something specific with this item, or always keep some", verdict.Rule is { Action: not RuleAction.Lock } || app.Config.Cleanup.Rules.AmountToKeep(def.Id) > 0 ? Theme.Accent : null))
            ImGui.OpenPopup("rule");

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(8, 8)).Push(ImGuiStyleVar.ItemSpacing, ui.S(8, 6));
        using var popup = ImRaii.Popup("rule");
        if (!popup)
            return;

        RuleMenu.Draw(def, verdict.Rule?.Action, action => app.SetRule(def.Id, hq, action));
        ImGui.Separator();
        ui.AmountToKeep(def.Id, 200 * app.Scale);
    }

    private void DrawDetails(Verdict verdict)
    {
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(12, 10)).Push(ImGuiStyleVar.ItemSpacing, ui.S(8, 4));
        using var tooltip = ImRaii.Tooltip();
        var stack = verdict.Stack;
        ui.ItemName(stack.Def, stack.IsHq, stack.Quantity);
        Widgets.Text(verdict.Reason, ColorOf(verdict));

        foreach (var protection in verdict.Protections.Where(p => p.Text != verdict.Reason))
            Widgets.Text(protection.Text, Theme.Locked);
        foreach (var tip in verdict.Tips)
            Widgets.Text(tip, Theme.Accent);

        ImGui.Separator();
        void Line(string label, string value)
        {
            Widgets.Text(label, Theme.Muted);
            ImGui.SameLine(170 * app.Scale);
            ImGui.Text(value);
        }

        Line("Vendor pays", stack.CanSellToVendor ? $"{Widgets.Gil(stack.VendorUnitPrice)} each" : "not interested");
        if (stack.CanDeliver)
            Line("Grand Company pays", $"{stack.Def.ExpertDeliverySeals:N0} seals");
        if (verdict.Reserved > 0)
            Line("Leaves your bags", $"{verdict.Quantity:N0} of {stack.Quantity:N0}");
        if (!stack.Def.Marketable)
        {
            Line("Market", "cannot be listed");
            return;
        }

        if (verdict.Quote is not { } quote)
        {
            Line("Market", "not checked yet");
            return;
        }

        var quality = quote.For(stack.IsHq);
        Line($"Lowest on {app.WorldName}", quality.MinListing is { } low ? Widgets.Gil((long)low) : "nobody is selling");
        Line("Average sale", quality.AverageSale is { } average ? Widgets.Gil((long)average) : "no recent sales");
        Line("Sold per day", $"{quality.DailySales:0.#}");
        if (quality.DataCenterMinListing is { } elsewhere)
            Line("Lowest in data center", Widgets.Gil((long)elsewhere));
        if (verdict.Price is { } price)
            Line("Suggested price", $"{Widgets.Gil(price.UnitPrice)} ({price.Basis})");
        if (quote.UploadedAt is { } uploaded)
            Line("Prices from", Age(DateTimeOffset.UtcNow - uploaded));
    }

    private static string Age(TimeSpan age) => age switch
    {
        { TotalMinutes: < 2 } => "just now",
        { TotalHours: < 1 } => $"{(int)age.TotalMinutes} minutes ago",
        { TotalHours: < 48 } => $"{(int)age.TotalHours} hours ago",
        _ => $"{(int)age.TotalDays} days ago",
    };

    private void DrawConfirmation()
    {
        const string title = "Are you sure?";
        if (this.confirming is not { } action)
            return;

        // Everything may have been sold by hand or unticked in the meantime.
        var items = app.Verdicts.Where(v => v.Action == action && app.IsSelected(v)).OrderByDescending(v => v.Value).ToList();
        if (items.Count == 0 || (action == CleanupAction.Market && app.Listings.Count == 0))
        {
            this.confirming = null;
            return;
        }

        if (!ImGui.IsPopupOpen(title))
            ImGui.OpenPopup(title);

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(18, 16));
        ImGui.SetNextWindowPos(ImGui.GetWindowPos() + (ImGui.GetWindowSize() / 2), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        using var popup = ImRaii.PopupModal(title, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoTitleBar);
        if (!popup)
            return;

        ui.Heading(action switch
        {
            CleanupAction.Vendor => $"Sell {items.Count} stacks to a vendor?",
            CleanupAction.Market => $"Create {app.Listings.Count} market listings?",
            CleanupAction.Deliver => $"Hand in {items.Count} pieces of gear for {items.Sum(v => v.Value):N0} seals?",
            CleanupAction.Desynth => $"Desynthesize {items.Count} pieces of gear?",
            _ => $"Discard {items.Count} stacks for good?",
        });
        Widgets.Text(
            action switch
            {
                CleanupAction.Vendor => "You can buy back the last ten sales until you leave the vendor.",
                CleanupAction.Market => "Please do not use the retainer windows until it is done.",
                CleanupAction.Deliver => "Gear you hand in cannot be recovered.",
                CleanupAction.Desynth => "Desynthesized gear cannot be recovered.",
                _ => "Discarded items cannot be recovered.",
            },
            action is CleanupAction.Vendor or CleanupAction.Market ? Theme.Muted : Theme.Discard);

        var rowHeight = ImGui.GetTextLineHeightWithSpacing();
        using (var list = ImRaii.Child("list", new Vector2(420 * app.Scale, rowHeight * Math.Min(items.Count, 10))))
        {
            if (list)
            {
                foreach (var verdict in items)
                {
                    ui.ItemName(verdict.Stack.Def, verdict.Stack.IsHq, verdict.Quantity);
                    if (verdict.Value <= 0)
                        continue;
                    var text = action == CleanupAction.Deliver ? $"{verdict.Value:N0} seals" : Widgets.ShortGil(verdict.Value);
                    ImGui.SameLine(ImGui.GetContentRegionMax().X - ImGui.CalcTextSize(text).X);
                    Widgets.Text(text, Theme.Muted);
                }
            }
        }

        var width = 200 * app.Scale;
        var obstacle = app.WhyNot(action);
        if (obstacle is not null)
            ui.Notice(FontAwesomeIcon.InfoCircle, obstacle.Short, obstacle.Detail, width);
        else if (ui.Button("confirm", FontAwesomeIcon.Check, action == CleanupAction.Discard ? "Discard them" : "Go ahead", Theme.ForAction(action), width: width, filled: true))
        {
            app.Start(action);
            this.confirming = null;
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ui.Button("cancel", FontAwesomeIcon.Times, "Cancel", Theme.Muted, width: width))
        {
            this.confirming = null;
            ImGui.CloseCurrentPopup();
        }
    }
}

internal static class RuleMenu
{
    public static string Label(RuleAction? action) => action switch
    {
        RuleAction.Lock => "Locked",
        RuleAction.Vendor => "Always sell to vendor",
        RuleAction.Market => "Always list on market",
        RuleAction.Discard => "Always discard",
        RuleAction.Deliver => "Always hand in for seals",
        RuleAction.Desynth => "Always desynthesize",
        _ => "Decide automatically",
    };

    /// <summary>What can be chosen for an item. Things that only work with some gear show up only there.</summary>
    public static IEnumerable<RuleAction> Options(ItemDef? def)
    {
        yield return RuleAction.Lock;
        yield return RuleAction.Vendor;
        yield return RuleAction.Market;
        yield return RuleAction.Discard;
        if (def is { CanBeDelivered: true })
            yield return RuleAction.Deliver;
        if (def is { CanBeDesynthesized: true })
            yield return RuleAction.Desynth;
    }

    public static void Draw(ItemDef def, RuleAction? current, Action<RuleAction?> set)
    {
        foreach (var option in Options(def).Cast<RuleAction?>().Prepend(null))
        {
            if (ImGui.Selectable(Label(option), option == current))
                set(option);
        }
    }
}
