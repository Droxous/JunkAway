using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using JunkAway.Core;

namespace JunkAway.UI;

/// <summary>Everything the player has decided about single items, plus suggestions for what to lock.</summary>
internal sealed class RulesPage(IApp app, Widgets ui)
{
    private const int MaxResults = 12;

    private string search = string.Empty;
    private string searched = string.Empty;
    private IReadOnlyList<ItemDef> results = [];

    private string? notice;
    private DateTime noticeUntil;
    private ItemRules? offered;

    private readonly GroupRulesTab groups = new(app, ui);
    private readonly HashSet<uint> picked = [];
    private ItemRules? removed;

    public void Draw()
    {
        ui.Heading("Locks & rules", "Locked items always stay with you, whatever else is configured. You can also right-click any item in your inventory.");
        this.DrawImport();
        var tabsTop = ImGui.GetCursorPos();
        using (var tabs = ImRaii.TabBar("rules"))
        {
            if (tabs)
            {
                using (var tab = ImRaii.TabItem("Single items"))
                {
                    if (tab)
                        this.DrawItems();
                }

                using (var tab = ImRaii.TabItem($"Groups ({app.Config.Cleanup.Rules.Groups.Count})###groups"))
                {
                    if (tab)
                        this.groups.Draw();
                }
            }
        }

        // Sharing covers both, so it sits next to the tabs.
        ImGui.SetCursorPos(tabsTop);
        this.DrawSharing();
    }

    private void DrawItems()
    {
        this.DrawSearch();
        ImGui.Dummy(ui.S(0, 2));

        var suggestions = app.Verdicts
            .Where(v => v is { Rule: null, Group: null, IsHardProtected: false } && v.Protections.Count > 0)
            .DistinctBy(v => v.Stack.Def.Id)
            .OrderBy(v => v.Protections[0].Kind)
            .ToList();

        var spacing = 18 * app.Scale;
        var width = (ImGui.GetContentRegionAvail().X - spacing) * 0.54f;
        using (var left = ImRaii.Child("rules", new Vector2(width, 0)))
        {
            if (left)
                this.DrawRules();
        }

        ImGui.SameLine(0, spacing);
        using var right = ImRaii.Child("suggestions", Vector2.Zero);
        if (right)
            this.DrawSuggestions(suggestions);
    }

    private void DrawSearch()
    {
        ImGui.SetNextItemWidth(320 * app.Scale);
        ImGui.InputTextWithHint("##search", "Find any item to lock it or add a rule", ref this.search, 64);
        if (this.search.Trim().Length < 3)
            return;

        // Searching goes through every item in the game, so only do it when the text changes.
        if (this.search != this.searched)
        {
            this.searched = this.search;
            this.results = app.SearchItems(this.search.Trim(), MaxResults);
        }

        if (this.results.Count == 0)
        {
            Widgets.Text("No item with that name", Theme.Muted);
            return;
        }

        using var background = ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Panel);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(10, 8));
        var rowHeight = ImGui.GetFrameHeightWithSpacing();
        using var list = ImRaii.Child("results", new Vector2(0, (rowHeight * Math.Min(this.results.Count, 5)) + (12 * app.Scale)), false, ImGuiWindowFlags.AlwaysUseWindowPadding);
        if (!list)
            return;

        foreach (var def in this.results)
        {
            using var id = ImRaii.PushId(def.Id.ToString());
            this.DrawItemLabel(def, false, 260);
            ImGui.SameLine(ImGui.GetContentRegionMax().X - (200 * app.Scale) - ImGui.GetFrameHeight());
            this.DrawRuleCombo(def, false);
            this.DrawKeepButton(def.Id);
        }
    }

    private void DrawRules()
    {
        var rules = app.Config.Cleanup.Rules;

        // An amount to keep counts for both qualities, so it only needs a row of its own when neither has a rule.
        var rows = rules.Entries
            .Select(entry => (entry.Key, Rule: (ItemRule?)entry.Value, Split: ItemRules.Split(entry.Key)))
            .Concat(rules.KeepAtLeast.Keys
                .Where(itemId => rules.Find(itemId, false) is null && rules.Find(itemId, true) is null)
                .Select(itemId => (Key: ItemRules.Key(itemId, false), Rule: (ItemRule?)null, Split: (ItemId: itemId, Hq: false))))
            .Select(row => (row.Key, row.Rule, row.Split.Hq, Def: app.FindItem(row.Split.ItemId)))
            .OrderBy(row => row.Rule?.Action ?? (RuleAction)int.MaxValue)
            .ThenBy(row => row.Def?.Name, StringComparer.CurrentCulture)
            .ToList();
        ui.SectionTitle($"Your rules ({rows.Count})");
        this.picked.IntersectWith(rows.Select(row => row.Key));
        this.DrawRemoval(rows.ConvertAll(row => row.Key));
        if (rows.Count == 0)
        {
            Widgets.Wrapped("Nothing yet. Lock an item to keep it safe, or tell JunkAway to always sell something.", Theme.Muted);
            return;
        }

        using var list = ImRaii.Child("list", Vector2.Zero);
        if (!list)
            return;

        foreach (var (key, rule, hq, def) in rows)
        {
            using var id = ImRaii.PushId(key.ToString());
            this.DrawPick(key);
            if (def is null)
            {
                // Can happen after downgrading or with hand-edited files.
                ImGui.AlignTextToFramePadding();
                Widgets.Text($"Unknown item {key}", Theme.Faint);
                continue;
            }

            var comboWidth = 180 * app.Scale;
            this.DrawItemLabel(def, hq, 180 + 70);
            var left = ImGui.GetContentRegionMax().X - comboWidth - (ImGui.GetFrameHeight() * 2);
            ImGui.SameLine(left);
            this.DrawRuleCombo(def, hq);
            this.DrawKeepButton(def.Id);
            ImGui.SameLine(0, 0);
            if (ui.IconButton("remove", FontAwesomeIcon.Times, "Remove this rule"))
                this.Remove([key]);

            if (rules.AmountToKeep(def.Id) > 0 && rule?.Action != RuleAction.Lock)
            {
                ImGui.SetCursorPosX(left);
                ui.AmountToKeep(def.Id, comboWidth);
            }

            if (rule?.Action != RuleAction.Market)
                continue;

            var minimum = rule.MinUnitPrice;
            ImGui.SetCursorPosX(left);
            ImGui.SetNextItemWidth(comboWidth);
            if (ImGui.InputInt("##minimum", ref minimum, 0, 0, minimum == 0 ? "no minimum price" : "at least %d gil"))
            {
                rule.MinUnitPrice = Math.Clamp(minimum, 0, PriceAdvisor.MaxUnitPrice);
                app.ConfigChanged();
            }

            ui.Tooltip("Never list one of these for less. Click to edit.");
        }
    }

    private void DrawPick(uint key)
    {
        var size = ImGui.GetFrameHeight();
        var start = ImGui.GetCursorPos();
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, ui.S(3, 3)))
        {
            ImGui.SetCursorPosY(start.Y + ((size - ImGui.GetFrameHeight()) / 2));
            var isPicked = this.picked.Contains(key);
            if (ImGui.Checkbox("##pick", ref isPicked))
            {
                if (isPicked)
                    this.picked.Add(key);
                else
                    this.picked.Remove(key);
            }
        }

        ImGui.SetCursorPos(start + new Vector2(size + (4 * app.Scale), 0));
    }

    /// <summary>Tick everything, remove what is ticked, remove everything, and take that back.</summary>
    private void DrawRemoval(List<uint> keys)
    {
        const string popupName = "remove all rules";
        if (keys.Count > 0)
        {
            using (ImRaii.PushId("all"))
            {
                var all = this.picked.Count == keys.Count;
                var start = ImGui.GetCursorPos();
                var size = ImGui.GetFrameHeight();
                using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, ui.S(3, 3)))
                {
                    ImGui.SetCursorPosY(start.Y + ((size - ImGui.GetFrameHeight()) / 2));
                    if (ImGui.Checkbox("##pick", ref all))
                    {
                        this.picked.Clear();
                        if (all)
                            this.picked.UnionWith(keys);
                    }
                }

                ui.Tooltip("Tick or untick every rule");
                ImGui.SetCursorPos(start + new Vector2(size + (4 * app.Scale), 0));
            }

            var count = this.picked.Count;
            if (ui.Button("remove picked", FontAwesomeIcon.TrashAlt, count > 0 ? $"Remove {count} ticked" : "Remove ticked", count > 0 ? Theme.Discard : null, count > 0))
                this.Remove(this.picked);
            ui.Tooltip(count > 0 ? "The items themselves stay, only your rules for them are removed." : "Tick the rules you want to remove first.");
            ImGui.SameLine();
            if (ui.Button("remove all", FontAwesomeIcon.Times, "Remove all"))
                ImGui.OpenPopup(popupName);
        }

        if (this.removed is not null)
        {
            if (keys.Count > 0)
                ImGui.SameLine();
            if (ui.Button("undo", FontAwesomeIcon.Undo, "Undo", Theme.Accent))
            {
                app.Config.Cleanup.Rules.Restore(this.removed);
                this.removed = null;
                app.ConfigChanged();
            }

            ui.Tooltip("Brings back the rules you removed last");
        }

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(12, 12));
        using var popup = ImRaii.Popup(popupName);
        if (!popup)
            return;

        ImGui.Text($"Remove all {keys.Count} rules for single items, including your locks?");
        Widgets.Text("JunkAway then decides on its own again what may be sold.", Theme.Muted);
        if (ui.Button("yes", FontAwesomeIcon.TrashAlt, "Remove all", Theme.Discard, filled: true))
        {
            this.Remove(keys);
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ui.Button("no", FontAwesomeIcon.Times, "Cancel", Theme.Muted))
            ImGui.CloseCurrentPopup();
    }

    private void Remove(IEnumerable<uint> keys)
    {
        this.removed = app.Config.Cleanup.Rules.Remove(keys);
        this.picked.Clear();
        app.ConfigChanged();
    }

    private void DrawSuggestions(List<Verdict> suggestions)
    {
        ui.SectionTitle($"Worth keeping ({suggestions.Count})", "JunkAway holds these back on its own. Lock them to make that permanent.");
        if (suggestions.Count == 0)
        {
            Widgets.Wrapped("No special items found in your bags right now.", Theme.Muted);
            return;
        }

        if (ui.Button("lock all", FontAwesomeIcon.Lock, $"Lock all {suggestions.Count}", Theme.Locked))
        {
            foreach (var verdict in suggestions)
                app.Config.Cleanup.Rules.Set(verdict.Stack.Def.Id, verdict.Stack.IsHq, RuleAction.Lock);
            app.ConfigChanged();
        }

        using var list = ImRaii.Child("list", Vector2.Zero);
        if (!list)
            return;

        var iconSize = 32 * app.Scale;
        foreach (var verdict in suggestions)
        {
            var stack = verdict.Stack;
            using var id = ImRaii.PushId(stack.Def.Id.ToString());
            var top = ImGui.GetCursorPosY();
            ui.ItemIcon(stack, iconSize);
            ImGui.SameLine(0, 10 * app.Scale);
            using (ImRaii.Group())
            using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ui.S(8, 0)))
            {
                ui.ItemName(stack.Def, stack.IsHq);
                Widgets.Text(verdict.Reason, Theme.Muted);
            }

            ImGui.SameLine(ImGui.GetContentRegionMax().X - ImGui.GetFrameHeight());
            ImGui.SetCursorPosY(top + ((iconSize - ImGui.GetFrameHeight()) / 2));
            if (ui.IconButton("lock", FontAwesomeIcon.LockOpen, "Lock this item"))
                app.SetRule(stack.Def.Id, stack.IsHq, RuleAction.Lock);
            ImGui.SetCursorPosY(top + iconSize + (8 * app.Scale));
        }
    }

    /// <summary>Icon and name, leaving the given width free at the end of the line.</summary>
    private void DrawItemLabel(ItemDef def, bool hq, float reserved)
    {
        var size = ImGui.GetFrameHeight();
        var origin = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X - (reserved * app.Scale);
        ImGui.PushClipRect(origin, origin + new Vector2(width, size), true);
        using (ImRaii.Group())
        {
            ImGui.Dummy(new Vector2(size));
            app.DrawIcon(def.IconId, hq, origin, origin + new Vector2(size), 1);
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ui.ItemName(def, hq);
        }

        ImGui.PopClipRect();
        ui.Tooltip(def.Name);
    }

    private void DrawKeepButton(uint itemId)
    {
        ImGui.SameLine(0, 0);
        var amount = app.Config.Cleanup.Rules.AmountToKeep(itemId);
        if (ui.IconButton("keep", FontAwesomeIcon.LayerGroup, amount > 0 ? $"You always keep {amount:N0} of these" : "Always keep some of these", amount > 0 ? Theme.Accent : null))
            ImGui.OpenPopup("keep");

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(8, 8));
        using var popup = ImRaii.Popup("keep");
        if (popup)
            ui.AmountToKeep(itemId, 200 * app.Scale);
    }

    /// <summary>Buttons at the end of the line that turn rules into text and back.</summary>
    private void DrawSharing()
    {
        var rules = app.Config.Cleanup.Rules;
        var width = 110 * app.Scale;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var left = ImGui.GetContentRegionMax().X - (width * 2) - spacing;
        if (this.notice is not null && DateTime.UtcNow < this.noticeUntil)
        {
            ImGui.SetCursorPosX(left - ImGui.CalcTextSize(this.notice).X - spacing);
            ImGui.AlignTextToFramePadding();
            Widgets.Text(this.notice, Theme.Muted);
            ImGui.SameLine();
        }

        ImGui.SetCursorPosX(left);
        if (ui.Button("export", FontAwesomeIcon.Copy, "Export", enabled: rules.Entries.Count + rules.KeepAtLeast.Count + rules.Groups.Count > 0, width: width))
        {
            ImGui.SetClipboardText(RuleShare.Export(rules));
            this.Notify("Copied, ready to paste");
        }

        ui.Tooltip("Copies your locks, rules and amounts to keep as text, to send to a friend or to keep as a backup. Your own characters already share them.");
        ImGui.SameLine();
        if (ui.Button("import", FontAwesomeIcon.Paste, "Import", width: width))
        {
            this.offered = RuleShare.Import(ImGui.GetClipboardText(), id => app.FindItem(id) is not null);
            if (this.offered is null)
                this.Notify("No JunkAway rules in the clipboard");
        }

        ui.Tooltip("Reads rules from the clipboard. You see what is in there before anything changes.");
    }

    private void Notify(string text)
    {
        this.notice = text;
        this.noticeUntil = DateTime.UtcNow.AddSeconds(4);
    }

    private void DrawImport()
    {
        const string title = "Import rules";
        if (this.offered is not { } theirs)
            return;

        if (!ImGui.IsPopupOpen(title))
            ImGui.OpenPopup(title);

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(18, 16));
        ImGui.SetNextWindowPos(ImGui.GetWindowPos() + (ImGui.GetWindowSize() / 2), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        using var popup = ImRaii.PopupModal(title, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoTitleBar);
        if (!popup)
            return;

        ui.Heading("Import these rules?");
        foreach (var group in theirs.Entries.Values.GroupBy(r => r.Action).OrderBy(g => g.Key))
        {
            Widgets.Text($"{RuleMenu.Label(group.Key)}: {group.Count():N0}", Theme.ForRule(group.Key));
        }

        if (theirs.KeepAtLeast.Count > 0)
            Widgets.Text($"Amounts to keep: {theirs.KeepAtLeast.Count:N0}", Theme.Text);
        foreach (var group in theirs.Groups.GroupBy(g => g.Action).OrderBy(g => g.Key))
            Widgets.Text($"Groups, {RuleMenu.Label(group.Key).ToLowerInvariant()}: {group.Count():N0}", Theme.ForRule(group.Key));

        var mine = app.Config.Cleanup.Rules;
        var conflicts = RuleShare.CountConflicts(mine, theirs);
        Widgets.Text(
            conflicts == 0 ? "Adding them changes none of your own rules." : $"Adding them changes {conflicts:N0} of your own rules. Your locks stay in any case.",
            Theme.Muted);

        var width = 150 * app.Scale;
        void Finish()
        {
            this.offered = null;
            ImGui.CloseCurrentPopup();
        }

        if (ui.Button("add", FontAwesomeIcon.Plus, "Add to mine", Theme.Accent, width: width, filled: true))
        {
            RuleShare.Merge(mine, theirs);
            app.ConfigChanged();
            Finish();
        }

        ImGui.SameLine();
        if (ui.Button("replace", FontAwesomeIcon.ExchangeAlt, "Replace mine", Theme.Discard, width: width))
        {
            app.Config.Cleanup.Rules = theirs;
            this.removed = null;
            app.ConfigChanged();
            Finish();
        }

        ui.Tooltip("Removes all of your own rules first, including your locks.");
        ImGui.SameLine();
        if (ui.Button("cancel", FontAwesomeIcon.Times, "Cancel", Theme.Muted, width: width))
            Finish();
    }

    private void DrawRuleCombo(ItemDef def, bool hq)
    {
        var current = app.Config.Cleanup.Rules.Find(def.Id, hq)?.Action;
        ImGui.SetNextItemWidth(180 * app.Scale);
        using var combo = ImRaii.Combo("##rule", RuleMenu.Label(current));
        if (combo)
            RuleMenu.Draw(def, current, action => app.SetRule(def.Id, hq, action));
    }
}
