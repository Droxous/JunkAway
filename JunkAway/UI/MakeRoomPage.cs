using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using JunkAway.Core;

namespace JunkAway.UI;

/// <summary>The easiest way to a number of free bag slots, and what has piled up in the saddlebag and with retainers.</summary>
internal sealed class MakeRoomPage
{
    private readonly IApp app;
    private readonly Widgets ui;
    private readonly RunBanner banner;
    private readonly Action<CleanupAction> begin;
    private readonly ArmouryView armoury;
    private bool showArmoury;

    public MakeRoomPage(IApp app, Widgets ui, RunBanner banner, Action<CleanupAction> begin)
    {
        (this.app, this.ui, this.banner, this.begin) = (app, ui, banner, begin);
        this.armoury = new ArmouryView(app, ui, this.DrawStep);
    }

    private const int MostSlots = 140;

    private int wanted = 20;

    public void Draw()
    {
        this.ui.Heading("Make room", this.showArmoury
            ? "Spare gear piles up here. See what no job of yours needs anymore."
            : "Say how many bag slots you need, and see the least painful way to get them.");
        this.banner.Draw();
        if (this.ui.Chip("Bags", null, !this.showArmoury, Theme.Accent))
            this.showArmoury = false;
        ImGui.SameLine();
        if (this.ui.Chip("Armoury chest", null, this.showArmoury, Theme.Accent))
            this.showArmoury = true;

        if (this.showArmoury)
        {
            this.armoury.Draw();
            return;
        }

        var spacing = 18 * this.app.Scale;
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
        ImGui.Dummy(this.ui.S(0, 2));
        ImGui.AlignTextToFramePadding();
        ImGui.Text("Free up");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110 * this.app.Scale);
        if (ImGui.InputInt("##wanted", ref this.wanted, 1, 10))
            this.wanted = Math.Clamp(this.wanted, 1, MostSlots);
        ImGui.SameLine();
        var free = MostSlots - this.app.Verdicts.Count(v => v.Stack.Area == BagArea.Inventory);
        ImGui.Text("slots");
        ImGui.SameLine();
        Widgets.Text($"({free} are free now)", Theme.Faint);

        var plan = this.app.PlanSpace(this.wanted);
        this.ui.ProgressBar(plan.Slots / (float)plan.Wanted, plan.IsEnough ? Theme.Market : Theme.Vendor, 4);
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
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, this.ui.S(14, 10)))
        using (var panel = ImRaii.Child("step", new Vector2(0, ImGui.GetTextLineHeightWithSpacing() + ImGui.GetFrameHeight() + (18 * this.app.Scale)), false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar))
        {
            if (!panel)
                return;

            var buttonWidth = 170 * this.app.Scale;
            var top = ImGui.GetCursorPosY();
            using (ImRaii.Group())
            {
                this.ui.Icon(icon, color);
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
        var isIdle = this.app.Run is not { IsRunning: true };
        switch (step.Kind)
        {
            case SpaceStepKind.Merge:
                if (this.ui.Button("go", FontAwesomeIcon.Play, "Combine", color, isIdle, width))
                    this.app.MakeRoom(stowGear: false);
                break;
            case SpaceStepKind.Stow:
                if (this.ui.Button("go", FontAwesomeIcon.Play, "Stow gear", color, isIdle, width))
                    this.app.MakeRoom(stowGear: true);
                break;
            case SpaceStepKind.Store when this.app.WhyNotStore is { } obstacle:
                this.ui.Notice(FontAwesomeIcon.InfoCircle, "Open the storage", obstacle, width);
                break;
            case SpaceStepKind.Store:
                if (this.ui.Button("go", FontAwesomeIcon.Play, "Store", color, isIdle, width))
                    this.app.StoreDuplicates();
                break;
            case SpaceStepKind.CleanUp when step.Action is { } action:
                if (this.app.WhyNot(action) is { } reason)
                    this.ui.Notice(FontAwesomeIcon.InfoCircle, reason.Short, reason.Detail, width);
                else if (this.ui.Button("go", FontAwesomeIcon.Play, "Start", color, width: width))
                    this.begin(action);
                this.ui.Tooltip("Works on everything that is ticked for this on the clean-up page");
                break;
        }
    }

    private void DrawItems(IReadOnlyList<Verdict> items)
    {
        const int most = 12;
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, this.ui.S(12, 10)).Push(ImGuiStyleVar.ItemSpacing, this.ui.S(8, 4));
        using var tooltip = ImRaii.Tooltip();
        foreach (var item in items.Take(most))
            this.ui.ItemName(item.Stack.Def, item.Stack.IsHq, item.Stack.Quantity);
        if (items.Count > most)
            Widgets.Text($"and {items.Count - most} more", Theme.Muted);
    }

    /// <summary>Nothing speaks for keeping these but the lack of a better idea, so the player has to decide.</summary>
    private void DrawSuggestions(IReadOnlyList<Verdict> items)
    {
        var comboWidth = 170 * this.app.Scale;
        foreach (var item in items)
        {
            var stack = item.Stack;
            using var id = ImRaii.PushId($"{stack.Container}/{stack.Slot}");
            var size = 32 * this.app.Scale;
            var top = ImGui.GetCursorPosY();
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (14 * this.app.Scale));
            this.ui.ItemIcon(stack, size);
            ImGui.SameLine(0, 10 * this.app.Scale);
            var origin = ImGui.GetCursorScreenPos();
            ImGui.PushClipRect(origin, origin + new Vector2(ImGui.GetContentRegionAvail().X - comboWidth - (22 * this.app.Scale), size + (8 * this.app.Scale)), true);
            using (ImRaii.Group())
            using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, this.ui.S(8, 0)))
            {
                this.ui.ItemName(stack.Def, stack.IsHq, stack.Quantity);
                Widgets.Text(item.Reason, Theme.Faint);
            }

            ImGui.PopClipRect();
            if (ImGui.IsItemHovered())
                this.ui.Tooltip(item.Reason);

            ImGui.SameLine(ImGui.GetContentRegionMax().X - comboWidth - (14 * this.app.Scale));
            ImGui.SetCursorPosY(top + ((size - ImGui.GetFrameHeight()) / 2));
            ImGui.SetNextItemWidth(comboWidth);
            using (var combo = ImRaii.Combo("##rule", "What to do?"))
            {
                if (combo)
                    RuleMenu.Draw(stack.Def, null, action => this.app.SetRule(stack.Def.Id, stack.IsHq, action));
            }

            ImGui.SetCursorPosY(top + size + (8 * this.app.Scale));
        }
    }

    private void DrawStorages()
    {
        var junk = this.app.Storages.Sum(s => s.Junk.Count());
        this.ui.SectionTitle("In storage", "Things you would not keep in your bags take up room here too. Fetch them, and they show up on the clean-up page.");
        var obstacle = this.app.WhyNotFetch;
        var width = 170 * this.app.Scale;
        if (obstacle is not null)
            this.ui.Notice(FontAwesomeIcon.InfoCircle, obstacle.Short, obstacle.Detail, width);
        else if (this.ui.Button("fetch", FontAwesomeIcon.Download, "Fetch junk", Theme.Accent, width: width))
            this.app.FetchJunk();
        this.ui.Tooltip("Brings junk from the open saddlebag or retainer to your bags. With the list of your retainers open, all of them are visited. Nothing is sold yet, and five bag slots stay free.");

        if (this.app.Storages.Count == 0)
        {
            ImGui.Dummy(this.ui.S(0, 2));
            Widgets.Wrapped("Open your saddlebag or a retainer's inventory once, and what is in there shows up here until you log out.", Theme.Faint);
            return;
        }

        Widgets.Text(junk == 0 ? "No junk in what you have opened so far" : $"{junk} {(junk == 1 ? "stack" : "stacks")} of junk in what you have opened so far", Theme.Muted);
        using var list = ImRaii.Child("list", Vector2.Zero);
        if (!list)
            return;

        foreach (var storage in this.app.Storages)
        {
            using var id = ImRaii.PushId(storage.Name);
            var items = storage.Junk.OrderBy(v => v.Action).ThenByDescending(v => v.Value).ToList();
            ImGui.Dummy(this.ui.S(0, 2));
            ImGui.Text(storage.Name);
            ImGui.SameLine();
            Widgets.Text($"{storage.Items.Count} of {storage.Size} slots used", Theme.Faint);
            foreach (var item in items)
            {
                var amount = item.Action == CleanupAction.Deliver ? $"{item.Value:N0} seals" : item.Value > 0 ? Widgets.ShortGil(item.Value) : string.Empty;
                var origin = ImGui.GetCursorScreenPos();
                ImGui.PushClipRect(origin, origin + new Vector2(ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(amount).X - (10 * this.app.Scale), ImGui.GetTextLineHeightWithSpacing()), true);
                using (ImRaii.Group())
                {
                    var size = ImGui.GetTextLineHeight();
                    this.ui.ItemIcon(item.Stack, size);
                    ImGui.SameLine();
                    this.ui.ItemName(item.Stack.Def, item.Stack.IsHq, item.Stack.Quantity);
                }

                ImGui.PopClipRect();
                this.ui.Tooltip(item.Reason);
                ImGui.SameLine(ImGui.GetContentRegionMax().X - ImGui.CalcTextSize(amount).X);
                Widgets.Text(amount, Theme.ForAction(item.Action));
            }
        }
    }
}
