using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using JunkAway.Core;

namespace JunkAway.UI;

/// <summary>The easiest way to a number of free bag slots, and what has piled up in the saddlebag and with retainers.</summary>
internal sealed class MakeRoomPage(IApp app, Widgets ui, RunBanner banner, Action<CleanupAction> begin)
{
    private const int MostSlots = 140;

    private int wanted = 20;

    public void Draw()
    {
        ui.Heading("Make room", "Say how many bag slots you need, and see the least painful way to get them.");
        banner.Draw();

        var spacing = 18 * app.Scale;
        var width = (ImGui.GetContentRegionAvail().X - spacing) * 0.58f;
        using (var left = ImRaii.Child("plan", new Vector2(width, 0)))
        {
            if (left)
                this.DrawPlan();
        }

        ImGui.SameLine(0, spacing);
        using var right = ImRaii.Child("storages", Vector2.Zero);
        if (right)
            this.DrawStorages();
    }

    private static (FontAwesomeIcon Icon, Vector4 Color, string Title) Describe(SpaceStep step) => (step.Kind, step.Action) switch
    {
        (SpaceStepKind.Merge, _) => (FontAwesomeIcon.LayerGroup, Theme.Accent, "Combine partial stacks"),
        (SpaceStepKind.Stow, _) => (FontAwesomeIcon.Tshirt, Theme.Accent, "Move gear to the armoury chest"),
        (SpaceStepKind.Store, _) => (FontAwesomeIcon.BoxOpen, Theme.Accent, "Store duplicates"),
        (SpaceStepKind.Consider, _) => (FontAwesomeIcon.Lightbulb, Theme.Locked, "Could you do without these?"),
        (_, CleanupAction.Vendor) => (FontAwesomeIcon.Store, Theme.Vendor, "Sell junk to a vendor"),
        (_, CleanupAction.Market) => (FontAwesomeIcon.BalanceScale, Theme.Market, "List on the market"),
        (_, CleanupAction.Deliver) => (FontAwesomeIcon.Medal, Theme.Deliver, "Hand in for seals"),
        (_, CleanupAction.Desynth) => (FontAwesomeIcon.Recycle, Theme.Desynth, "Desynthesize"),
        _ => (FontAwesomeIcon.TrashAlt, Theme.Discard, "Discard what nobody buys"),
    };

    private void DrawPlan()
    {
        ImGui.Dummy(ui.S(0, 2));
        ImGui.AlignTextToFramePadding();
        ImGui.Text("Free up");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110 * app.Scale);
        if (ImGui.InputInt("##wanted", ref this.wanted, 1, 10))
            this.wanted = Math.Clamp(this.wanted, 1, MostSlots);
        ImGui.SameLine();
        var free = MostSlots - app.Verdicts.Count(v => v.Stack.Area == BagArea.Inventory);
        ImGui.Text("slots");
        ImGui.SameLine();
        Widgets.Text($"({free} are free now)", Theme.Faint);

        var plan = app.PlanSpace(this.wanted);
        ui.ProgressBar(plan.Slots / (float)plan.Wanted, plan.IsEnough ? Theme.Market : Theme.Vendor, 4);
        Widgets.Wrapped(
            plan.IsEnough
                ? plan.Steps.Count == 1 ? "This one step is enough:" : $"These {plan.Steps.Count} steps are enough, from the easiest to the hardest:"
                : plan.Steps.Count == 0
                    ? "Everything in your bags is protected or was locked by you, so there is nothing to suggest."
                    : $"Only {plan.Slots} slots can be freed without touching anything that is protected:",
            Theme.Muted);

        using var list = ImRaii.Child("steps", Vector2.Zero);
        if (!list)
            return;
        foreach (var step in plan.Steps)
            this.DrawStep(step);
    }

    private void DrawStep(SpaceStep step)
    {
        var (icon, color, title) = Describe(step);
        using var id = ImRaii.PushId($"{step.Kind}{step.Action}");
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Panel))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(14, 10)))
        using (var panel = ImRaii.Child("step", new Vector2(0, ImGui.GetTextLineHeightWithSpacing() + ImGui.GetFrameHeight() + (18 * app.Scale)), false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar))
        {
            if (!panel)
                return;

            var buttonWidth = 170 * app.Scale;
            var top = ImGui.GetCursorPosY();
            using (ImRaii.Group())
            {
                ui.Icon(icon, color);
                ImGui.SameLine();
                ImGui.Text(title);
                Widgets.Text($"Frees {step.Slots} {(step.Slots == 1 ? "slot" : "slots")}", Theme.Muted);
            }

            if (ImGui.IsItemHovered())
                this.DrawItems(step.Items);

            ImGui.SameLine(ImGui.GetContentRegionMax().X - buttonWidth);
            ImGui.SetCursorPosY(top + ((ImGui.GetContentRegionMax().Y - top - ImGui.GetFrameHeight()) / 2));
            this.DrawStepButton(step, color, buttonWidth);
        }

        if (step.Kind == SpaceStepKind.Consider)
            this.DrawSuggestions(step.Items);
    }

    private void DrawStepButton(SpaceStep step, Vector4 color, float width)
    {
        var isIdle = app.Run is not { IsRunning: true };
        switch (step.Kind)
        {
            case SpaceStepKind.Merge:
                if (ui.Button("go", FontAwesomeIcon.Play, "Combine", color, isIdle, width))
                    app.MakeRoom(stowGear: false);
                break;
            case SpaceStepKind.Stow:
                if (ui.Button("go", FontAwesomeIcon.Play, "Stow gear", color, isIdle, width))
                    app.MakeRoom(stowGear: true);
                break;
            case SpaceStepKind.Store when app.WhyNotStore is { } obstacle:
                ui.Notice(FontAwesomeIcon.InfoCircle, "Open the storage", obstacle, width);
                break;
            case SpaceStepKind.Store:
                if (ui.Button("go", FontAwesomeIcon.Play, "Store", color, isIdle, width))
                    app.StoreDuplicates();
                break;
            case SpaceStepKind.CleanUp when step.Action is { } action:
                if (app.WhyNot(action) is { } reason)
                    ui.Notice(FontAwesomeIcon.InfoCircle, reason.Short, reason.Detail, width);
                else if (ui.Button("go", FontAwesomeIcon.Play, "Start", color, width: width))
                    begin(action);
                ui.Tooltip("Works on everything that is ticked for this on the clean-up page");
                break;
        }
    }

    private void DrawItems(IReadOnlyList<Verdict> items)
    {
        const int most = 12;
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(12, 10)).Push(ImGuiStyleVar.ItemSpacing, ui.S(8, 4));
        using var tooltip = ImRaii.Tooltip();
        foreach (var item in items.Take(most))
            ui.ItemName(item.Stack.Def, item.Stack.IsHq, item.Stack.Quantity);
        if (items.Count > most)
            Widgets.Text($"and {items.Count - most} more", Theme.Muted);
    }

    /// <summary>Nothing speaks for keeping these but the lack of a better idea, so the player has to decide.</summary>
    private void DrawSuggestions(IReadOnlyList<Verdict> items)
    {
        var comboWidth = 170 * app.Scale;
        foreach (var item in items)
        {
            var stack = item.Stack;
            using var id = ImRaii.PushId($"{stack.Container}/{stack.Slot}");
            var size = 32 * app.Scale;
            var top = ImGui.GetCursorPosY();
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (14 * app.Scale));
            ui.ItemIcon(stack, size);
            ImGui.SameLine(0, 10 * app.Scale);
            var origin = ImGui.GetCursorScreenPos();
            ImGui.PushClipRect(origin, origin + new Vector2(ImGui.GetContentRegionAvail().X - comboWidth - (22 * app.Scale), size + (8 * app.Scale)), true);
            using (ImRaii.Group())
            using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ui.S(8, 0)))
            {
                ui.ItemName(stack.Def, stack.IsHq, stack.Quantity);
                Widgets.Text(item.Reason, Theme.Faint);
            }

            ImGui.PopClipRect();
            if (ImGui.IsItemHovered())
                ui.Tooltip(item.Reason);

            ImGui.SameLine(ImGui.GetContentRegionMax().X - comboWidth - (14 * app.Scale));
            ImGui.SetCursorPosY(top + ((size - ImGui.GetFrameHeight()) / 2));
            ImGui.SetNextItemWidth(comboWidth);
            using (var combo = ImRaii.Combo("##rule", "What to do?"))
            {
                if (combo)
                    RuleMenu.Draw(stack.Def, null, action => app.SetRule(stack.Def.Id, stack.IsHq, action));
            }

            ImGui.SetCursorPosY(top + size + (8 * app.Scale));
        }
    }

    private void DrawStorages()
    {
        var junk = app.Storages.Sum(s => s.Junk.Count());
        ui.SectionTitle("In storage", "Things you would not keep in your bags take up room here too. Fetch them, and they show up on the clean-up page.");
        var obstacle = app.WhyNotFetch;
        var width = 170 * app.Scale;
        if (obstacle is not null)
            ui.Notice(FontAwesomeIcon.InfoCircle, obstacle.Short, obstacle.Detail, width);
        else if (ui.Button("fetch", FontAwesomeIcon.Download, "Fetch junk", Theme.Accent, width: width))
            app.FetchJunk();
        ui.Tooltip("Brings junk from the open saddlebag or retainer to your bags. With the list of your retainers open, all of them are visited. Nothing is sold yet, and five bag slots stay free.");

        if (app.Storages.Count == 0)
        {
            ImGui.Dummy(ui.S(0, 2));
            Widgets.Wrapped("Open your saddlebag or a retainer's inventory once, and what is in there shows up here until you log out.", Theme.Faint);
            return;
        }

        Widgets.Text(junk == 0 ? "No junk in what you have opened so far" : $"{junk} {(junk == 1 ? "stack" : "stacks")} of junk in what you have opened so far", Theme.Muted);
        using var list = ImRaii.Child("list", Vector2.Zero);
        if (!list)
            return;

        foreach (var storage in app.Storages)
        {
            using var id = ImRaii.PushId(storage.Name);
            var items = storage.Junk.OrderBy(v => v.Action).ThenByDescending(v => v.Value).ToList();
            ImGui.Dummy(ui.S(0, 2));
            ImGui.Text(storage.Name);
            ImGui.SameLine();
            Widgets.Text($"{storage.Items.Count} of {storage.Size} slots used", Theme.Faint);
            foreach (var item in items)
            {
                var amount = item.Action == CleanupAction.Deliver ? $"{item.Value:N0} seals" : item.Value > 0 ? Widgets.ShortGil(item.Value) : string.Empty;
                var origin = ImGui.GetCursorScreenPos();
                ImGui.PushClipRect(origin, origin + new Vector2(ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(amount).X - (10 * app.Scale), ImGui.GetTextLineHeightWithSpacing()), true);
                using (ImRaii.Group())
                {
                    var size = ImGui.GetTextLineHeight();
                    ui.ItemIcon(item.Stack, size);
                    ImGui.SameLine();
                    ui.ItemName(item.Stack.Def, item.Stack.IsHq, item.Stack.Quantity);
                }

                ImGui.PopClipRect();
                ui.Tooltip(item.Reason);
                ImGui.SameLine(ImGui.GetContentRegionMax().X - ImGui.CalcTextSize(amount).X);
                Widgets.Text(amount, Theme.ForAction(item.Action));
            }
        }
    }
}
