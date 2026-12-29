using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using JunkAway.Core;
using JunkAway.Services;

namespace JunkAway.UI;

internal sealed class HistoryPage(IApp app, Widgets ui)
{
    private bool showPractice;

    public void Draw()
    {
        var entries = app.History.Where(e => this.showPractice || !e.Practice).ToList();
        var real = app.History.Where(e => !e.Practice).ToList();

        this.DrawTotal("Earned at vendors", Widgets.Gil(Sum(real, CleanupAction.Vendor)), Theme.Vendor);
        ImGui.SameLine(0, 44 * app.Scale);
        this.DrawTotal("Listed on the market", Widgets.Gil(Sum(real, CleanupAction.Market)), Theme.Market);
        ImGui.SameLine(0, 44 * app.Scale);
        var seals = Sum(real, CleanupAction.Deliver);
        if (seals > 0)
        {
            this.DrawTotal("Handed in", $"{seals:N0} seals", Theme.Deliver);
            ImGui.SameLine(0, 44 * app.Scale);
        }

        var desynthesized = real.Count(e => e.Action == CleanupAction.Desynth);
        if (desynthesized > 0)
        {
            this.DrawTotal("Desynthesized", $"{desynthesized:N0} items", Theme.Desynth);
            ImGui.SameLine(0, 44 * app.Scale);
        }

        this.DrawTotal("Discarded", $"{real.Count(e => e.Action == CleanupAction.Discard)} stacks", Theme.Discard);
        ImGui.Dummy(ui.S(0, 2));

        ui.Toggle("Show practice runs", this.showPractice, value => this.showPractice = value);
        var clearWidth = 130 * app.Scale;
        ImGui.SameLine(ImGui.GetContentRegionMax().X - clearWidth);
        if (ui.Button("clear", FontAwesomeIcon.TrashAlt, "Clear history", enabled: app.History.Count > 0, width: clearWidth))
            ImGui.OpenPopup("clear history");
        this.DrawClearPopup();

        if (entries.Count == 0)
        {
            ui.Empty(FontAwesomeIcon.History, "No history yet", "Sold, listed and discarded items will show up here.");
            return;
        }

        this.DrawTable(entries);
    }

    private static long Sum(List<HistoryEntry> entries, CleanupAction action) => entries.Where(e => e.Action == action && !e.IsPriceChange).Sum(e => e.Gil);

    private void DrawTotal(string label, string value, Vector4 color)
    {
        using var group = ImRaii.Group();
        Widgets.Text(label, Theme.Muted);
        ImGui.SetWindowFontScale(1.45f);
        Widgets.Text(value, color);
        ImGui.SetWindowFontScale(1f);
    }

    private void DrawClearPopup()
    {
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(12, 12));
        using var popup = ImRaii.Popup("clear history");
        if (!popup)
            return;

        ImGui.Text("Forget all entries?");
        if (ui.Button("yes", FontAwesomeIcon.TrashAlt, "Clear history", Theme.Discard))
        {
            app.ClearHistory();
            ImGui.CloseCurrentPopup();
        }
    }

    private void DrawTable(List<HistoryEntry> entries)
    {
        using var table = ImRaii.Table("history", 4, ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX, ImGui.GetContentRegionAvail());
        if (!table)
            return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("When", ImGuiTableColumnFlags.WidthFixed, 130 * app.Scale);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("What happened", ImGuiTableColumnFlags.WidthFixed, 250 * app.Scale);
        ImGui.TableSetupColumn("Earned", ImGuiTableColumnFlags.WidthFixed, 110 * app.Scale);
        ImGui.TableHeadersRow();

        var clipper = ImGui.ImGuiListClipper();
        clipper.Begin(entries.Count);
        while (clipper.Step())
        {
            for (var i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
            {
                var entry = entries[^(i + 1)];
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                Widgets.Text(entry.Time.ToString("g"), Theme.Muted);

                ImGui.TableNextColumn();
                var size = ImGui.GetTextLineHeight();
                var origin = ImGui.GetCursorScreenPos();
                ImGui.Dummy(new Vector2(size));
                app.DrawIcon(entry.IconId, entry.IsHq, origin, origin + new Vector2(size), 1);
                ImGui.SameLine();
                ImGui.Text(entry.Quantity > 1 ? $"{entry.Name} x{entry.Quantity:N0}" : entry.Name);

                ImGui.TableNextColumn();
                var action = entry.Action switch
                {
                    _ when entry.IsPriceChange => $"Price changed from {entry.OldPrice:N0}",
                    CleanupAction.Vendor => "Sold to vendor",
                    CleanupAction.Market => "Listed on market",
                    CleanupAction.Deliver => "Handed in for seals",
                    CleanupAction.Desynth => "Desynthesized",
                    _ => "Discarded",
                };
                Widgets.Text(entry.Practice ? $"{action} (practice)" : action, entry.Practice ? Theme.Faint : Theme.ForAction(entry.Action));

                ImGui.TableNextColumn();
                Widgets.Text(entry.Gil > 0 ? entry.Action == CleanupAction.Deliver ? $"{entry.Gil:N0} seals" : $"{entry.Gil:N0}" : "-", entry.Practice ? Theme.Faint : Theme.Text);
            }
        }

        clipper.End();
        clipper.Destroy();
    }
}
