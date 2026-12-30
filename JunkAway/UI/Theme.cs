using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using JunkAway.Core;

namespace JunkAway.UI;

/// <summary>Colors and window style. One hue per action, used consistently everywhere.</summary>
internal static class Theme
{
    public static readonly Vector4 Background = Rgb(0x15181E);
    public static readonly Vector4 Sidebar = Rgb(0x101318);
    public static readonly Vector4 Panel = Rgb(0x1D222A);
    public static readonly Vector4 PanelHover = Rgb(0x262C36);
    public static readonly Vector4 PanelActive = Rgb(0x303744);
    public static readonly Vector4 Line = Rgb(0x2C333E);

    public static readonly Vector4 Text = Rgb(0xE6E9EE);
    public static readonly Vector4 Muted = Rgb(0x98A2B1);
    public static readonly Vector4 Faint = Rgb(0x6B7585);

    public static readonly Vector4 Accent = Rgb(0x7FA7FF);
    public static readonly Vector4 Vendor = Rgb(0xF0B95B);
    public static readonly Vector4 Market = Rgb(0x55C9A6);
    public static readonly Vector4 Discard = Rgb(0xEC7368);
    public static readonly Vector4 Deliver = Rgb(0xE58FC0);
    public static readonly Vector4 Desynth = Rgb(0x5BBFE8);
    public static readonly Vector4 Extract = Rgb(0xB4D65F);
    public static readonly Vector4 Keep = Rgb(0x8792A3);
    public static readonly Vector4 Locked = Rgb(0xB79CF5);
    public static readonly Vector4 HighQuality = Rgb(0xF3D27A);

    /// <summary>Tints for organize groups, chosen to stay apart when next to each other.</summary>
    private static readonly Vector4[] GroupColors =
    [
        Rgb(0x6C9BFF), Rgb(0x5FD08A), Rgb(0xE9706B), Rgb(0xE7B04E), Rgb(0xA88BF0), Rgb(0x4EC6D0), Rgb(0xB4C957), Rgb(0xD982B8),
        Rgb(0xF08D57), Rgb(0x52B7F0), Rgb(0xC4A1FF), Rgb(0x9FB08B), Rgb(0xF2A0A0), Rgb(0x70DDC2), Rgb(0xD9C27A), Rgb(0x8E9DF2),
    ];

    public static Vector4 ForAction(CleanupAction action) => action switch
    {
        CleanupAction.Vendor => Vendor,
        CleanupAction.Market => Market,
        CleanupAction.Discard => Discard,
        CleanupAction.Deliver => Deliver,
        CleanupAction.Desynth => Desynth,
        CleanupAction.Extract => Extract,
        _ => Keep,
    };

    public static Vector4 ForRule(RuleAction action) => action switch
    {
        RuleAction.Lock => Locked,
        RuleAction.Vendor => Vendor,
        RuleAction.Market => Market,
        RuleAction.Discard => Discard,
        RuleAction.Deliver => Deliver,
        _ => Desynth,
    };

    public static Vector4 ForGroup(int index) => index < 0 ? Faint : GroupColors[index % GroupColors.Length];

    public static Vector4 ForRarity(int rarity) => rarity switch
    {
        2 => Rgb(0x9ADE9F),
        3 => Rgb(0x7DB2FF),
        4 => Rgb(0xC09BF2),
        7 => Rgb(0xEE9ACB),
        _ => Text,
    };

    public static Vector4 Fade(this Vector4 color, float alpha) => color with { W = color.W * alpha };

    public static uint U32(this Vector4 color) => ImGui.ColorConvertFloat4ToU32(color);

    /// <summary>Applies the style. Has to be in effect before the window begins.</summary>
    public static IDisposable Push(float scale)
    {
        var colors = ImRaii.PushColor(ImGuiCol.WindowBg, Background)
            .Push(ImGuiCol.ChildBg, Vector4.Zero)
            .Push(ImGuiCol.PopupBg, Rgb(0x1A1F27))
            .Push(ImGuiCol.TitleBg, Sidebar)
            .Push(ImGuiCol.TitleBgActive, Sidebar)
            .Push(ImGuiCol.TitleBgCollapsed, Sidebar)
            .Push(ImGuiCol.Border, Line)
            .Push(ImGuiCol.Separator, Line)
            .Push(ImGuiCol.Text, Text)
            .Push(ImGuiCol.TextDisabled, Muted)
            .Push(ImGuiCol.FrameBg, Panel)
            .Push(ImGuiCol.FrameBgHovered, PanelHover)
            .Push(ImGuiCol.FrameBgActive, PanelActive)
            .Push(ImGuiCol.Button, Panel)
            .Push(ImGuiCol.ButtonHovered, PanelHover)
            .Push(ImGuiCol.ButtonActive, PanelActive)
            .Push(ImGuiCol.Header, PanelHover)
            .Push(ImGuiCol.HeaderHovered, PanelHover)
            .Push(ImGuiCol.HeaderActive, PanelActive)
            .Push(ImGuiCol.CheckMark, Accent)
            .Push(ImGuiCol.SliderGrab, Accent)
            .Push(ImGuiCol.SliderGrabActive, Accent)
            .Push(ImGuiCol.TableHeaderBg, Sidebar)
            .Push(ImGuiCol.TableRowBg, Vector4.Zero)
            .Push(ImGuiCol.TableRowBgAlt, new Vector4(1, 1, 1, 0.015f))
            .Push(ImGuiCol.TableBorderLight, Line.Fade(0.6f))
            .Push(ImGuiCol.TableBorderStrong, Line)
            .Push(ImGuiCol.ScrollbarBg, Vector4.Zero)
            .Push(ImGuiCol.ScrollbarGrab, PanelActive)
            .Push(ImGuiCol.Tab, Vector4.Zero)
            .Push(ImGuiCol.TabHovered, PanelHover)
            .Push(ImGuiCol.TabActive, PanelActive)
            .Push(ImGuiCol.TabUnfocused, Vector4.Zero)
            .Push(ImGuiCol.TabUnfocusedActive, PanelActive)
            .Push(ImGuiCol.ResizeGrip, Line)
            .Push(ImGuiCol.ResizeGripHovered, PanelActive)
            .Push(ImGuiCol.ResizeGripActive, Accent)
            .Push(ImGuiCol.TextSelectedBg, Accent.Fade(0.35f))
            .Push(ImGuiCol.NavHighlight, Accent.Fade(0.6f));
        var styles = ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, 8 * scale)
            .Push(ImGuiStyleVar.ChildRounding, 6 * scale)
            .Push(ImGuiStyleVar.FrameRounding, 5 * scale)
            .Push(ImGuiStyleVar.PopupRounding, 6 * scale)
            .Push(ImGuiStyleVar.GrabRounding, 5 * scale)
            .Push(ImGuiStyleVar.TabRounding, 5 * scale)
            .Push(ImGuiStyleVar.ScrollbarRounding, 6 * scale)
            .Push(ImGuiStyleVar.ScrollbarSize, 10 * scale)
            .Push(ImGuiStyleVar.WindowPadding, Vector2.Zero)
            .Push(ImGuiStyleVar.FramePadding, new Vector2(10, 6) * scale)
            .Push(ImGuiStyleVar.ItemSpacing, new Vector2(8, 8) * scale)
            .Push(ImGuiStyleVar.CellPadding, new Vector2(8, 5) * scale)
            .Push(ImGuiStyleVar.FrameBorderSize, 1)
            .Push(ImGuiStyleVar.WindowBorderSize, 1)
            .Push(ImGuiStyleVar.PopupBorderSize, 1);
        return new Scope(colors, styles);
    }

    private static Vector4 Rgb(uint value) =>
        new(((value >> 16) & 0xFF) / 255f, ((value >> 8) & 0xFF) / 255f, (value & 0xFF) / 255f, 1);

    private sealed class Scope(IDisposable colors, IDisposable styles) : IDisposable
    {
        public void Dispose()
        {
            styles.Dispose();
            colors.Dispose();
        }
    }
}
