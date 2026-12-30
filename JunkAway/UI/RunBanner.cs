using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace JunkAway.UI;

/// <summary>Progress of the current run or the outcome of the last one, wherever something can be started.</summary>
internal sealed class RunBanner(IApp app, Widgets ui)
{
    public void Draw()
    {
        if (app.Run is not { } run)
            return;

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
}
