using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using JunkAway.Core;

namespace JunkAway.UI;

/// <summary>Editor for rules that cover many items at once.</summary>
internal sealed class GroupRulesTab(IApp app, Widgets ui)
{
    private static readonly (int Rarity, string Name)[] Rarities = [(0, "Any rarity"), (1, "White"), (2, "Green"), (3, "Blue"), (4, "Relic")];

    private (int Index, GroupRule Rule)? removed;

    private List<GroupRule> Groups => app.Config.Cleanup.Rules.Groups;

    public void Draw()
    {
        Widgets.Wrapped(
            "A rule applies to everything that meets all of its conditions. The first rule that fits decides, and rules for single items come before them. "
            + "Protected items stay protected, and nothing valuable is given away.",
            Theme.Muted);
        if (ui.Button("add", FontAwesomeIcon.Plus, "Add a group rule", Theme.Accent))
        {
            this.Groups.Add(new GroupRule { Action = RuleAction.Vendor });
            app.ConfigChanged();
        }

        if (this.removed is { } last)
        {
            ImGui.SameLine();
            if (ui.Button("undo", FontAwesomeIcon.Undo, "Undo", Theme.Accent))
            {
                this.Groups.Insert(Math.Min(last.Index, this.Groups.Count), last.Rule);
                this.removed = null;
                app.ConfigChanged();
            }

            ui.Tooltip("Brings back the rule you removed last");
        }

        if (this.Groups.Count == 0)
        {
            ui.Empty(FontAwesomeIcon.Filter, "No group rules yet", "For example: hand in all green gear up to item level 600, or lock everything with \"map\" in its name.");
            return;
        }

        using var list = ImRaii.Child("groups", Vector2.Zero);
        if (!list)
            return;

        // Whatever a click changes takes effect after drawing, as the list must not change on the way.
        Action? change = null;
        for (var i = 0; i < this.Groups.Count; i++)
        {
            using var id = ImRaii.PushId(i);
            change = this.DrawGroup(this.Groups[i], i) ?? change;
        }

        if (change is null)
            return;
        change();
        app.ConfigChanged();
    }

    private Action? DrawGroup(GroupRule group, int index)
    {
        Action? change = null;
        using var background = ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Panel);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(14, 10));
        using var frames = ImRaii.PushColor(ImGuiCol.FrameBg, Theme.PanelHover);
        var height = (ImGui.GetFrameHeight() * 2) + (28 * app.Scale);
        using var panel = ImRaii.Child("group", new Vector2(0, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar);
        if (!panel)
            return null;

        var top = ImGui.GetCursorPosY();
        ImGui.SetCursorPosY(top + (5 * app.Scale));
        ui.Toggle(string.Empty, group.Enabled, v => change = () => group.Enabled = v, "Switch this rule on or off");
        ImGui.SameLine();
        ImGui.SetCursorPosY(top);
        ImGui.SetNextItemWidth(210 * app.Scale);
        using (ImRaii.PushColor(ImGuiCol.Text, group.Enabled ? Theme.ForRule(group.Action) : Theme.Faint))
        using (var combo = ImRaii.Combo("##action", RuleMenu.Label(group.Action)))
        {
            if (combo)
            {
                foreach (var option in Enum.GetValues<RuleAction>())
                {
                    using var color = ImRaii.PushColor(ImGuiCol.Text, Theme.ForRule(option));
                    if (ImGui.Selectable(RuleMenu.Label(option), option == group.Action))
                        change = () => group.Action = option;
                }
            }
        }

        ImGui.SameLine();
        ImGui.SetCursorPosY(top);
        ImGui.AlignTextToFramePadding();
        this.DrawEffect(group);

        var buttons = ImGui.GetFrameHeight() * 3;
        ImGui.SameLine(ImGui.GetContentRegionMax().X - buttons);
        ImGui.SetCursorPosY(top);
        if (ui.IconButton("up", FontAwesomeIcon.ArrowUp, "Decides before the rule above", enabled: index > 0))
            change = () => (this.Groups[index - 1], this.Groups[index]) = (this.Groups[index], this.Groups[index - 1]);
        ImGui.SameLine(0, 0);
        ImGui.SetCursorPosY(top);
        if (ui.IconButton("down", FontAwesomeIcon.ArrowDown, "Decides after the rule below", enabled: index < this.Groups.Count - 1))
            change = () => (this.Groups[index + 1], this.Groups[index]) = (this.Groups[index], this.Groups[index + 1]);
        ImGui.SameLine(0, 0);
        ImGui.SetCursorPosY(top);
        if (ui.IconButton("remove", FontAwesomeIcon.Times, "Remove this rule"))
        {
            change = () =>
            {
                this.removed = (index, group);
                this.Groups.RemoveAt(index);
            };
        }

        ImGui.SetCursorPosY(top + ImGui.GetFrameHeightWithSpacing());
        return this.DrawConditions(group) ?? change;
    }

    private void DrawEffect(GroupRule group)
    {
        if (!group.HasConditions)
        {
            Widgets.Text("Does nothing until you choose a condition", Theme.Vendor);
            return;
        }

        if (!group.Enabled)
        {
            Widgets.Text("Switched off", Theme.Faint);
            return;
        }

        var matches = app.Verdicts.Where(v => v.Group == group).ToList();
        var kept = group.Action == RuleAction.Lock ? 0 : matches.Count(v => v.Action == CleanupAction.Keep);
        Widgets.Text(
            $"Fits {matches.Count} {(matches.Count == 1 ? "stack" : "stacks")} right now{(kept > 0 ? kept == 1 ? ", 1 of them stays" : $", {kept} of them stay" : string.Empty)}",
            Theme.Muted);
        if (matches.Count == 0 || !ImGui.IsItemHovered())
            return;

        const int most = 14;
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(12, 10)).Push(ImGuiStyleVar.ItemSpacing, ui.S(8, 4));
        using var tooltip = ImRaii.Tooltip();
        foreach (var match in matches.OrderBy(v => v.Action == CleanupAction.Keep).Take(most))
        {
            ui.ItemName(match.Stack.Def, match.Stack.IsHq, match.Stack.Quantity);
            if (group.Action == RuleAction.Lock || match.Action != CleanupAction.Keep)
                continue;
            ImGui.SameLine();
            Widgets.Text($"stays: {match.Reason}", Theme.Locked);
        }

        if (matches.Count > most)
            Widgets.Text($"and {matches.Count - most} more", Theme.Muted);
    }

    private Action? DrawConditions(GroupRule group)
    {
        Action? change = null;
        ImGui.SetNextItemWidth(140 * app.Scale);
        using (var combo = ImRaii.Combo("##kind", group.Kind is { } current ? current.Label() : group.OnlyGear ? "Any gear" : "Any type"))
        {
            if (combo)
            {
                void Option(string label, bool onlyGear, ItemKind? kind)
                {
                    if (ImGui.Selectable(label, group.OnlyGear == onlyGear && group.Kind == kind))
                        change = () => (group.OnlyGear, group.Kind) = (onlyGear, kind);
                }

                Option("Any type", false, null);
                Option("Any gear", true, null);
                foreach (var kind in Enum.GetValues<ItemKind>().Except([ItemKind.SoulCrystal, ItemKind.Crystal, ItemKind.Currency]))
                    Option(kind.Label(), false, kind);
            }
        }

        ImGui.SameLine();
        var name = group.Name;
        ImGui.SetNextItemWidth(150 * app.Scale);
        if (ImGui.InputTextWithHint("##name", "Name contains", ref name, 64))
            change = () => group.Name = name;
        ImGui.SameLine();
        ImGui.SetNextItemWidth(112 * app.Scale);
        using (var combo = ImRaii.Combo("##rarity", Rarities.First(r => r.Rarity == group.Rarity).Name))
        {
            if (combo)
            {
                foreach (var (rarity, label) in Rarities)
                {
                    if (ImGui.Selectable(label, rarity == group.Rarity))
                        change = () => group.Rarity = rarity;
                }
            }
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(112 * app.Scale);
        using (var combo = ImRaii.Combo("##quality", QualityName(group.Hq)))
        {
            if (combo)
            {
                foreach (var quality in new bool?[] { null, false, true })
                {
                    if (ImGui.Selectable(QualityName(quality), quality == group.Hq))
                        change = () => group.Hq = quality;
                }
            }
        }

        ImGui.SameLine();
        change = this.DrawLevel("##min", "from", "Lowest item level, 0 for any", group.MinItemLevel, v => group.MinItemLevel = v) ?? change;
        ImGui.SameLine();
        return this.DrawLevel("##max", "up to", "Highest item level, 0 for any", group.MaxItemLevel, v => group.MaxItemLevel = v) ?? change;
    }

    private static string QualityName(bool? hq) => hq switch { null => "Any quality", true => "HQ", false => "Normal" };

    private Action? DrawLevel(string id, string label, string help, int value, Action<int> set)
    {
        ImGui.SetNextItemWidth(92 * app.Scale);
        var changed = ImGui.InputInt(id, ref value, 0, 0, value == 0 ? $"{label} any" : $"{label} %d");
        ui.Tooltip($"{help}. Click to edit.");
        return changed ? () => set(Math.Clamp(value, 0, GroupRule.HighestItemLevel)) : null;
    }
}
