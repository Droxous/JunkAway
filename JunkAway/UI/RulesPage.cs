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

    public void Draw()
    {
        ui.Heading("Locks & rules", "Locked items are never sold, listed or discarded, whatever else is configured. You can also right-click any item in your inventory.");
        this.DrawSearch();
        ImGui.Dummy(ui.S(0, 2));

        var suggestions = app.Verdicts
            .Where(v => v is { Rule: null, IsHardProtected: false } && v.Protections.Count > 0)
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
            this.DrawItemLabel(def, false, 220);
            ImGui.SameLine(ImGui.GetContentRegionMax().X - (200 * app.Scale));
            this.DrawRuleCombo(def.Id, false);
        }
    }

    private void DrawRules()
    {
        var rules = app.Config.Cleanup.Rules.Entries;
        ui.SectionTitle($"Your rules ({rules.Count})");
        if (rules.Count == 0)
        {
            Widgets.Wrapped("Nothing yet. Lock an item to keep it safe, or tell JunkAway to always sell something.", Theme.Muted);
            return;
        }

        using var list = ImRaii.Child("list", Vector2.Zero);
        if (!list)
            return;

        var rows = rules
            .Select(entry => (entry.Key, Rule: entry.Value, Split: ItemRules.Split(entry.Key)))
            .Select(row => (row.Key, row.Rule, row.Split.Hq, Def: app.FindItem(row.Split.ItemId)))
            .OrderBy(row => row.Rule.Action)
            .ThenBy(row => row.Def?.Name, StringComparer.CurrentCulture)
            .ToList();
        foreach (var (key, rule, hq, def) in rows)
        {
            using var id = ImRaii.PushId(key.ToString());
            if (def is null)
            {
                // Can happen after downgrading or with hand-edited files.
                Widgets.Text($"Unknown item {key}", Theme.Faint);
                continue;
            }

            var comboWidth = 180 * app.Scale;
            this.DrawItemLabel(def, hq, 180 + 40);
            var right = ImGui.GetContentRegionMax().X;
            ImGui.SameLine(right - comboWidth - ImGui.GetFrameHeight());
            this.DrawRuleCombo(def.Id, hq);
            ImGui.SameLine(0, 0);
            if (ui.IconButton("remove", FontAwesomeIcon.Times, "Remove this rule"))
                app.SetRule(def.Id, hq, null);

            if (rule.Action != RuleAction.Market)
                continue;

            var minimum = rule.MinUnitPrice;
            ImGui.SetCursorPosX(right - comboWidth - ImGui.GetFrameHeight());
            ImGui.SetNextItemWidth(comboWidth);
            if (ImGui.InputInt("##minimum", ref minimum, 0, 0, minimum == 0 ? "no minimum price" : "at least %d gil"))
            {
                rule.MinUnitPrice = Math.Clamp(minimum, 0, PriceAdvisor.MaxUnitPrice);
                app.ConfigChanged();
            }

            ui.Tooltip("Never list one of these for less. Click to edit.");
        }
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

    private void DrawRuleCombo(uint itemId, bool hq)
    {
        var current = app.Config.Cleanup.Rules.Find(itemId, hq)?.Action;
        ImGui.SetNextItemWidth(180 * app.Scale);
        using var combo = ImRaii.Combo("##rule", RuleMenu.Label(current));
        if (combo)
            RuleMenu.Draw(current, action => app.SetRule(itemId, hq, action));
    }
}
