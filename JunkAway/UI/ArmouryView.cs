using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using JunkAway.Core;

namespace JunkAway.UI;

/// <summary>How full the armoury chest is, what can leave it, and why the rest stays.</summary>
internal sealed class ArmouryView(IApp app, Widgets ui, Action<SpaceStep> drawStep)
{
    private static readonly CleanupAction[] Actions =
        [CleanupAction.Vendor, CleanupAction.Deliver, CleanupAction.Desynth, CleanupAction.Market, CleanupAction.Discard];

    /// <summary>Name of the section to look at, or null for all of them.</summary>
    private string? chosen;

    private CleanupSettings Cleanup => app.Config.Cleanup;

    public void Draw()
    {
        var spacing = 18 * app.Scale;
        var width = (ImGui.GetContentRegionAvail().X - spacing) * 0.34f;
        using (var left = ImRaii.Child("sections", new Vector2(width, 0)))
        {
            if (left)
                this.DrawSections();
        }

        ImGui.SameLine(0, spacing);
        using var right = ImRaii.Child("pieces", Vector2.Zero);
        if (right)
            this.DrawPieces();
    }

    private static string WhyKept(Verdict verdict) => verdict switch
    {
        { IsPastEndgame: true } => "Blue gear from earlier expansions",
        { Protections: [var first, ..] } => first.Kind switch
        {
            ProtectionKind.Locked => "Locked by you",
            ProtectionKind.Gearset => "Part of a gear set",
            ProtectionKind.SoulCrystal => "Soul crystals",
            ProtectionKind.Upgrade => "The best you have for a job",
            ProtectionKind.Leveling => "For a job that is almost there",
            ProtectionKind.ItemLevel => "Close to your best gear",
            ProtectionKind.Melded => "Has materia attached",
            ProtectionKind.Spiritbound => "Ready to have its materia extracted",
            ProtectionKind.Armoire => "Fits into the armoire",
            ProtectionKind.Personalized => "Glamoured, dyed or crested",
            ProtectionKind.Rarity => "Rare gear",
            ProtectionKind.UniqueUntradable => "Hard to replace",
            ProtectionKind.QuestItem => "One of your quests asks for it",
            ProtectionKind.Wanted => "Another plugin still needs it",
            _ => "Protected",
        },
        { Action: not CleanupAction.Keep } => "Unticked by you",
        _ => "Nobody buys it, or its price is unclear",
    };

    private void DrawSections()
    {
        ui.SectionTitle("How full it is", "Pick a section to look at it alone.");
        foreach (var section in app.Sections.Where(s => !s.IsInventory))
        {
            using var id = ImRaii.PushId(section.Name);
            var used = section.Items.Count;
            var free = section.SlotCount - used;
            var color = free == 0 ? Theme.Discard : free < SpacePlanner.ArmouryReserve ? Theme.Vendor : Theme.Market;
            var amount = free == 0 ? "Full" : $"{used} / {section.SlotCount}";
            var origin = ImGui.GetCursorPos();
            var height = ImGui.GetTextLineHeight() + (18 * app.Scale);
            if (ImGui.Selectable("##section", this.chosen == section.Name, ImGuiSelectableFlags.None, new Vector2(0, height)))
                this.chosen = this.chosen == section.Name ? null : section.Name;
            if (free == 0)
                ui.Tooltip("Gear that you take off has no room here, so changing jobs can fail.");

            var next = ImGui.GetCursorPos();
            ImGui.SetCursorPos(origin + ui.S(6, 3));
            ImGui.Text(section.Name);
            ImGui.SameLine(ImGui.GetContentRegionMax().X - ImGui.CalcTextSize(amount).X - (6 * app.Scale));
            Widgets.Text(amount, free < SpacePlanner.ArmouryReserve ? color : Theme.Muted);
            ImGui.SetCursorPos(origin + new Vector2(6 * app.Scale, height - (9 * app.Scale)));
            ui.ProgressBar(used / (float)Math.Max(1, section.SlotCount), color, 4);
            ImGui.SetCursorPos(next);
        }
    }

    private void DrawPieces()
    {
        using var id = ImRaii.PushId("pieces");
        if (!this.Cleanup.IncludeArmoury)
        {
            ui.SectionTitle("What can go", "JunkAway leaves the armoury chest alone at the moment.");
            this.Toggle("Include the armoury chest", false, v => this.Cleanup.IncludeArmoury = v);
            return;
        }

        var section = app.Sections.FirstOrDefault(s => !s.IsInventory && s.Name == this.chosen);
        var places = section?.Items.Select(i => (i.Stack.Container, i.Stack.Slot)).ToHashSet();
        var pieces = app.Verdicts
            .Where(v => v.Stack.Area == BagArea.Armoury && places?.Contains((v.Stack.Container, v.Stack.Slot)) != false)
            .ToList();
        var leaving = pieces.Where(v => v.Action != CleanupAction.Keep && app.IsSelected(v)).ToList();

        var where = section is null ? "in the armoury chest" : $"under {section.Name}";
        ui.SectionTitle(
            leaving.Count == 0 ? "Nothing can go" : $"{leaving.Count} of {pieces.Count} can go",
            leaving.Count == 0
                ? $"Everything {where} is needed or protected. Below you see why."
                : section is null
                    ? "Hover to see the pieces. You can go through them one by one on the clean-up page."
                    : "Hover to see the pieces. The buttons work on all sections and on your bags.");
        foreach (var action in Actions)
        {
            var items = leaving.Where(v => v.Action == action).ToList();
            if (items.Count > 0)
                drawStep(new SpaceStep(SpaceStepKind.CleanUp, items.Count, items, action));
        }

        var staying = pieces.Except(leaving).GroupBy(WhyKept).OrderByDescending(g => g.Count()).ToList();
        if (staying.Count > 0)
        {
            ui.SectionTitle("Why the rest stays");
            foreach (var group in staying)
                this.DrawReason(group.Key, group.ToList());
        }

        ui.SectionTitle("Spare gear");
        this.Toggle(
            "Let go of spare gear that is easy to get again",
            this.Cleanup.ReleaseSpareGear,
            v => this.Cleanup.ReleaseSpareGear = v,
            "Below the level cap, only the best piece per job and slot stays. More about this under Settings, Protection.");
        this.Toggle(
            "Let go of gear that none of your jobs need any more",
            this.Cleanup.ReleaseOutgrownGear,
            v => this.Cleanup.ReleaseOutgrownGear = v,
            "Covers blue, unique and high level gear too, once your jobs have something at least as good. Many players keep blue gear from earlier expansions for glamours, and some of it takes a while to get back.");
    }

    private void DrawReason(string reason, List<Verdict> items)
    {
        const int most = 12;
        using (ImRaii.Group())
        {
            Widgets.Text($"{items.Count,3}", Theme.Text);
            ImGui.SameLine(40 * app.Scale);
            Widgets.Text(reason, Theme.Muted);
        }

        if (!ImGui.IsItemHovered())
            return;

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(12, 10)).Push(ImGuiStyleVar.ItemSpacing, ui.S(8, 4));
        using var tooltip = ImRaii.Tooltip();
        foreach (var item in items.Take(most))
        {
            ui.ItemName(item.Stack.Def, item.Stack.IsHq, item.Stack.Quantity);
            ImGui.SameLine();
            Widgets.Text(item.Reason, Theme.Faint);
        }

        if (items.Count > most)
            Widgets.Text($"and {items.Count - most} more", Theme.Muted);
    }

    private void Toggle(string label, bool value, Action<bool> set, string? help = null) => ui.Toggle(
        label,
        value,
        v =>
        {
            set(v);
            app.ConfigChanged();
        },
        help);
}
