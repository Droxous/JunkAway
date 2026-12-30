using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using JunkAway.Core;

namespace JunkAway.UI;

/// <summary>Tries every action out with a single, cheap item before anyone trusts it with a whole bag.</summary>
internal sealed class TestTab(IApp app, Widgets ui, RunBanner banner)
{
    private static readonly (CleanupAction Action, FontAwesomeIcon Icon, string Name, string Question, string Missing)[] Actions =
    [
        (CleanupAction.Vendor, FontAwesomeIcon.Store, "Sell to vendor", "Sell this to a vendor?", "Nothing to sell right now"),
        (CleanupAction.Market, FontAwesomeIcon.BalanceScale, "List on market", "Put this up for sale?", "Nothing to list right now"),
        (CleanupAction.Deliver, FontAwesomeIcon.Medal, "Hand in for seals", "Hand this in for good?", "Nothing to hand in right now"),
        (CleanupAction.Desynth, FontAwesomeIcon.Recycle, "Desynthesize", "Desynthesize this for good?", "Nothing to desynthesize right now"),
        (CleanupAction.Extract, FontAwesomeIcon.Gem, "Extract materia", "Extract the materia from this?", "No fully spiritbound gear right now"),
        (CleanupAction.Discard, FontAwesomeIcon.TrashAlt, "Discard", "Discard this for good?", "Nothing to discard right now"),
    ];

    private (CleanupAction Action, Verdict Target)? confirming;

    public void Draw()
    {
        ui.SectionTitle("Try it with one item", "Every button really does it, but only with the cheapest item that is ticked for it. If something goes wrong, copy the report and send it to the developer.");
        banner.Draw();
        foreach (var (action, icon, name, _, missing) in Actions)
            this.DrawAction(action, icon, name, missing);

        ImGui.Dummy(ui.S(0, 2));
        if (ui.Button("report", FontAwesomeIcon.Copy, "Copy report of the last run", enabled: app.Report is not null))
            ImGui.SetClipboardText(app.Report);
        ui.Tooltip(app.Report is null ? "There is a report once something has run since you logged in." : "Item names, what happened, and which windows were open. No names of characters or retainers.");
        this.DrawConfirmation();
    }

    private void DrawAction(CleanupAction action, FontAwesomeIcon icon, string name, string missing)
    {
        using var id = ImRaii.PushId((int)action);
        using var background = ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Panel);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(14, 8));
        var height = (ImGui.GetTextLineHeight() * 2) + (22 * app.Scale);
        using var panel = ImRaii.Child("action", new Vector2(0, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar);
        if (!panel)
            return;

        var top = ImGui.GetCursorPosY();
        var target = app.TestTarget(action);
        using (ImRaii.Group())
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ui.S(8, 4)))
        {
            ui.Icon(icon, Theme.ForAction(action));
            ImGui.SameLine();
            ImGui.SetCursorPosX(44 * app.Scale);
            ImGui.Text(name);
            ImGui.SetCursorPosX(44 * app.Scale);
            if (target is null)
                Widgets.Text(missing, Theme.Faint);
            else
                ui.ItemName(target.Stack.Def, target.Stack.IsHq, action is CleanupAction.Market or CleanupAction.Extract ? 1 : target.Quantity);
        }

        var middle = top + ((ImGui.GetContentRegionMax().Y - top) / 2);
        var buttonWidth = 180 * app.Scale;
        var checkLeft = 330 * app.Scale;
        ImGui.SetCursorPos(new Vector2(checkLeft, middle - (ImGui.GetTextLineHeight() / 2)));
        var origin = ImGui.GetCursorScreenPos();
        ImGui.PushClipRect(origin, origin + new Vector2(ImGui.GetContentRegionMax().X - buttonWidth - checkLeft - (10 * app.Scale), ImGui.GetTextLineHeightWithSpacing()), true);
        var check = app.Config.Checks.GetValueOrDefault(action);
        Widgets.Text(
            check switch
            {
                null => "Not tried yet",
                { Problem: { } problem } => $"Failed: {problem}",
                _ => $"Worked on {check.Time:d}, version {check.Version}",
            },
            check is null ? Theme.Faint : check.Problem is null ? Theme.Market : Theme.Discard);
        ImGui.PopClipRect();
        if (check?.Problem is { } detail)
            ui.Tooltip($"{detail}\n\nOn {check.Time:g}, version {check.Version}");

        ImGui.SetCursorPos(new Vector2(ImGui.GetContentRegionMax().X - buttonWidth, middle - (ImGui.GetFrameHeight() / 2)));
        if (target is null)
            ui.Notice(FontAwesomeIcon.Check, "No item for this", "Items show up here as soon as the clean-up page suggests this for one of them. You can also make a rule for a cheap item.", buttonWidth);
        else if (app.WhyNotTest(action) is { } obstacle)
            ui.Notice(FontAwesomeIcon.InfoCircle, obstacle.Short, obstacle.Detail, buttonWidth);
        else if (ui.Button("try", FontAwesomeIcon.Vial, "Try it", Theme.ForAction(action), width: buttonWidth))
            this.confirming = (action, target);
    }

    private void DrawConfirmation()
    {
        const string title = "Try one item?";
        if (this.confirming is not { } test)
            return;

        if (!ImGui.IsPopupOpen(title))
            ImGui.OpenPopup(title);

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(18, 16));
        ImGui.SetNextWindowPos(ImGui.GetWindowPos() + (ImGui.GetWindowSize() / 2), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        using var popup = ImRaii.PopupModal(title, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoTitleBar);
        if (!popup)
            return;

        var stack = test.Target.Stack;
        ui.Heading(Actions.First(a => a.Action == test.Action).Question);
        ui.ItemIcon(stack, ImGui.GetFrameHeight());
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ui.ItemName(stack.Def, stack.IsHq, test.Action == CleanupAction.Extract ? 1 : test.Target.Quantity);
        Widgets.Text(test.Action switch
        {
            CleanupAction.Vendor => "You can buy it back until you leave the vendor.",
            CleanupAction.Market => "You can take it back from your retainer at any time.",
            CleanupAction.Extract => "The gear itself stays with you.",
            _ => "It cannot be recovered afterwards.",
        }, test.Action is CleanupAction.Vendor or CleanupAction.Market or CleanupAction.Extract ? Theme.Muted : Theme.Discard);

        var width = 180 * app.Scale;
        void Close()
        {
            this.confirming = null;
            ImGui.CloseCurrentPopup();
        }

        if (app.WhyNotTest(test.Action) is { } obstacle)
        {
            ui.Notice(FontAwesomeIcon.InfoCircle, obstacle.Short, obstacle.Detail, width);
        }
        else if (ui.Button("confirm", FontAwesomeIcon.Check, "Go ahead", Theme.ForAction(test.Action), width: width, filled: true))
        {
            app.Test(test.Action, test.Target);
            Close();
        }

        ImGui.SameLine();
        if (ui.Button("cancel", FontAwesomeIcon.Times, "Cancel", Theme.Muted, width: width))
            Close();
    }
}
