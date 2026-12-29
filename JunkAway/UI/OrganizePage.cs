using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using JunkAway.Core;

namespace JunkAway.UI;

/// <summary>Editor for the order of item groups, with a live preview of the result.</summary>
internal sealed class OrganizePage(IApp app, Widgets ui)
{
    private bool showArmoury;
    private string armourySection = string.Empty;
    private bool showResult = true;
    private int? dragging;
    private Action? pendingChange;
    private string newText = string.Empty;

    private OrganizeSettings Settings => app.Config.Organize;

    public void Draw()
    {
        this.DrawHeader();
        ImGui.Dummy(ui.S(0, 2));

        var groupWidth = Math.Min(400 * app.Scale, ImGui.GetContentRegionAvail().X * 0.5f);
        using (var left = ImRaii.Child("groups", new Vector2(groupWidth, 0)))
        {
            if (left)
            {
                if (this.showArmoury)
                    this.DrawArmouryOptions();
                else
                    this.DrawGroups();
            }
        }

        ImGui.SameLine(0, 18 * app.Scale);
        using var right = ImRaii.Child("preview", Vector2.Zero);
        if (right)
            this.DrawPreview();
    }

    private void DrawHeader()
    {
        var moved = app.Sections.Sum(s => s.Moved);
        var busy = app.Run?.IsRunning == true;
        if (ui.Button("organize", FontAwesomeIcon.Magic, "Organize now", Theme.Accent, !busy, filled: true))
            app.Organize(stowGear: false);
        ui.Tooltip("Arranges your bags and every section of the armoury chest as shown in the preview.");
        ImGui.SameLine();
        if (ui.Button("stow", FontAwesomeIcon.Tshirt, "Stow gear and organize", enabled: !busy))
            app.Organize(stowGear: true);
        ui.Tooltip("First moves gear from your bags into free armoury chest slots, then organizes everything.");
        ImGui.SameLine();
        if (ui.Button("undo", FontAwesomeIcon.Undo, "Undo", enabled: app.CanUndoOrganize))
            app.UndoOrganize();
        ui.Tooltip("Restores the order from before the last time you organized. Combined stacks and stowed gear stay where they are.");
        ImGui.SameLine();
        if (ui.Button("store", FontAwesomeIcon.BoxOpen, "Store duplicates", enabled: app.WhyNotStore is null))
            app.StoreDuplicates();
        ui.Tooltip("Moves items from your bags onto the stacks that your saddlebag or retainers already have of them. Locked items, pages to leave alone and whatever is about to be sold stay."
            + (app.WhyNotStore is { } obstacle ? $"\n\n{obstacle}" : string.Empty));
        ImGui.SameLine(0, 16 * app.Scale);
        ImGui.AlignTextToFramePadding();
        Widgets.Text(
            busy ? $"{app.Run!.Title}: {app.Run.Status}" : moved == 0 ? "Everything is in order" : $"{moved} {(moved == 1 ? "item" : "items")} will move",
            moved == 0 ? Theme.Market : Theme.Muted);
    }

    private void DrawGroups()
    {
        var groups = this.Settings.Groups;
        Widgets.Text("Groups, in the order they fill your bags", Theme.Muted);
        ImGui.SameLine(ImGui.GetContentRegionMax().X - ImGui.GetFrameHeight());
        if (ui.IconButton("reset", FontAwesomeIcon.Undo, "Restore the default groups"))
            ImGui.OpenPopup("reset groups");
        this.DrawResetPopup();

        if (ui.Button("add", FontAwesomeIcon.Plus, "Add group", Theme.Accent, width: ImGui.GetContentRegionAvail().X))
            ImGui.OpenPopup("add group");
        this.DrawAddPopup();

        using var list = ImRaii.Child("list", Vector2.Zero);
        if (!list)
            return;

        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ui.S(6, 4));
        for (var i = 0; i < groups.Count; i++)
        {
            using var id = ImRaii.PushId(i);
            this.DrawGroup(groups, i);
        }

        // Changing the list while drawing it would make rows flicker, so that waits until the end.
        if (this.pendingChange is { } change)
        {
            this.pendingChange = null;
            change();
            app.ConfigChanged();
        }

        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            this.dragging = null;

        ImGui.Dummy(ui.S(0, 6));
        Widgets.Text("Pages to leave alone", Theme.Muted);
        for (var page = 0; page < 4; page++)
        {
            var ignored = this.Settings.IgnoredPages.Contains(page);
            if (ImGui.Checkbox($"Page {page + 1}", ref ignored))
            {
                if (ignored)
                    this.Settings.IgnoredPages.Add(page);
                else
                    this.Settings.IgnoredPages.Remove(page);
                app.ConfigChanged();
            }

            if (page < 3)
                ImGui.SameLine(0, 14 * app.Scale);
        }
    }

    private void DrawGroup(List<OrganizeGroup> groups, int index)
    {
        var group = groups[index];
        var height = ImGui.GetFrameHeight() + (6 * app.Scale);
        var origin = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();
        var color = Theme.ForGroup(index);

        var isDragged = this.dragging == index;
        draw.AddRectFilled(origin, origin + new Vector2(width, height), (isDragged ? Theme.PanelActive : Theme.Panel).U32(), 5 * app.Scale);
        draw.AddRectFilled(
            origin + ui.S(0, 5), origin + new Vector2(3 * app.Scale, height - (5 * app.Scale)), color.Fade(group.Enabled ? 1 : 0.25f).U32(), 2 * app.Scale);

        ImGui.SetCursorScreenPos(origin + ui.S(6, 3));
        ui.IconButton("handle", FontAwesomeIcon.GripVertical, "Drag to change the order");
        if (ImGui.IsItemActivated())
            this.dragging = index;

        ImGui.SameLine(0, 2 * app.Scale);
        var enabled = group.Enabled;
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, ui.S(3, 3)))
        {
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (3 * app.Scale));
            if (ImGui.Checkbox("##enabled", ref enabled))
            {
                group.Enabled = enabled;
                app.ConfigChanged();
            }
        }

        var controls = 192 * app.Scale;
        var removable = group.Type is not (OrganizeGroupType.Kind or OrganizeGroupType.Role);
        ImGui.SameLine(0, 6 * app.Scale);
        var textStart = ImGui.GetCursorScreenPos();
        var label = group.Label(app.Jobs);
        draw.PushClipRect(textStart with { Y = origin.Y }, new Vector2(origin.X + width - controls - (removable ? height : 0), origin.Y + height), true);
        draw.AddText(new Vector2(textStart.X, origin.Y + ((height - ImGui.GetTextLineHeight()) / 2)), (group.Enabled ? Theme.Text : Theme.Faint).U32(), label);
        draw.PopClipRect();

        if (removable)
        {
            ImGui.SetCursorScreenPos(new Vector2(origin.X + width - controls - ImGui.GetFrameHeight(), origin.Y + (3 * app.Scale)));
            if (ui.IconButton("remove", FontAwesomeIcon.Times, "Remove this group"))
                this.pendingChange = () => groups.RemoveAt(index);
        }

        ImGui.SetCursorScreenPos(new Vector2(origin.X + width - controls + (2 * app.Scale), origin.Y + (3 * app.Scale)));
        ui.EnumCombo("##sort", group.Sort, SortLabel, value =>
        {
            group.Sort = value;

            // For numbers, the interesting end is the top.
            group.Descending = value is not (OrganizeSort.Gear or OrganizeSort.Category or OrganizeSort.Name);
            app.ConfigChanged();
        }, 106 * app.Scale);
        ui.Tooltip("Order within the group");
        ImGui.SameLine(0, 0);
        if (ui.IconButton("direction", group.Descending ? FontAwesomeIcon.SortAmountDown : FontAwesomeIcon.SortAmountUp,
                group.Descending ? "Descending. Click to reverse." : "Ascending. Click to reverse."))
        {
            group.Descending = !group.Descending;
            app.ConfigChanged();
        }

        ImGui.SameLine(0, 0);
        if (ui.IconButton("start", group.Start switch
            {
                GroupStart.NewRow => FontAwesomeIcon.LevelDownAlt,
                GroupStart.NewPage => FontAwesomeIcon.File,
                _ => FontAwesomeIcon.AlignLeft,
            }, StartLabel(group.Start) + ". Click to change.", group.Start == GroupStart.Flow ? null : Theme.Accent))
        {
            group.Start = (GroupStart)(((int)group.Start + 1) % 3);
            app.ConfigChanged();
        }

        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(new Vector2(width, height));

        // The dragged row takes the place of the row under the cursor right away, so the preview follows along.
        if (this.dragging is { } from && from != index)
        {
            var mouse = ImGui.GetMousePos().Y;
            var middle = origin.Y + (height / 2);
            if ((from > index && mouse < middle) || (from < index && mouse > middle))
            {
                this.pendingChange = () =>
                {
                    var moving = groups[from];
                    groups.RemoveAt(from);
                    groups.Insert(index, moving);
                    this.dragging = index;
                };
            }
        }
    }

    private void DrawResetPopup()
    {
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(12, 12));
        using var popup = ImRaii.Popup("reset groups");
        if (!popup)
            return;

        ImGui.Text("Replace all groups with the defaults?");
        if (ui.Button("yes", FontAwesomeIcon.Undo, "Restore defaults", Theme.Discard))
        {
            this.Settings.Groups = OrganizeSettings.DefaultGroups();
            app.ConfigChanged();
            ImGui.CloseCurrentPopup();
        }
    }

    private void DrawAddPopup()
    {
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(12, 12));
        using var popup = ImRaii.Popup("add group");
        if (!popup)
            return;

        void Add(OrganizeGroup group)
        {
            // Special groups only make sense ahead of the general ones that would otherwise claim their items.
            this.Settings.Groups.Insert(0, group);
            app.ConfigChanged();
            ImGui.CloseCurrentPopup();
        }

        Widgets.Text("Gear for one job", Theme.Muted);
        this.DrawJobButtons(job => Add(new OrganizeGroup { Type = OrganizeGroupType.Job, JobId = job.Id, Sort = OrganizeSort.Gear }), _ => false);
        ImGui.Dummy(ui.S(0, 4));
        Widgets.Text("Items whose name contains", Theme.Muted);
        ImGui.SetNextItemWidth(220 * app.Scale);
        ImGui.InputTextWithHint("##text", "for example: map", ref this.newText, 64);
        ImGui.SameLine();
        if (ui.Button("add name", FontAwesomeIcon.Plus, "Add", enabled: this.newText.Trim().Length > 0))
        {
            Add(new OrganizeGroup { Type = OrganizeGroupType.NameContains, Text = this.newText.Trim(), Sort = OrganizeSort.Name });
            this.newText = string.Empty;
        }

        ImGui.Dummy(ui.S(0, 4));
        if (ui.Button("add gearset", FontAwesomeIcon.Tshirt, "Everything used in a gear set"))
            Add(new OrganizeGroup { Type = OrganizeGroupType.Gearset, Sort = OrganizeSort.Gear });
    }

    private void DrawJobButtons(Action<JobInfo> onClick, Func<JobInfo, bool> isActive)
    {
        var roles = app.Jobs.Values
            .Where(j => j.Role != JobRole.None && (j.Level > 0 || isActive(j)))
            .OrderBy(j => j.Priority)
            .GroupBy(j => j.Role);
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ui.S(4, 4));
        foreach (var role in roles)
        {
            var first = true;
            foreach (var job in role)
            {
                if (!first)
                {
                    ImGui.SameLine();
                    if (ImGui.GetContentRegionAvail().X < 44 * app.Scale)
                        ImGui.NewLine();
                }

                first = false;

                var active = isActive(job);
                using var color = ImRaii.PushColor(ImGuiCol.Button, active ? Theme.Accent.Fade(0.3f) : Theme.PanelHover);
                using var framePadding = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, ui.S(4, 4));
                if (ImGui.Button(job.Abbreviation, new Vector2(44 * app.Scale, 0)))
                    onClick(job);
                ui.Tooltip($"{job.Name}, level {job.Level}");
            }
        }
    }

    private void DrawArmouryOptions()
    {
        Widgets.Wrapped("These options apply to every section of the armoury chest.", Theme.Muted);
        ImGui.Dummy(ui.S(0, 4));
        ui.Toggle("Gear set items first", this.Settings.ArmouryGearsetsFirst, value =>
        {
            this.Settings.ArmouryGearsetsFirst = value;
            app.ConfigChanged();
        });

        ImGui.Dummy(ui.S(0, 4));
        Widgets.Text("Then sort by", Theme.Muted);
        ui.EnumCombo("##armourysort", this.Settings.ArmourySort, SortLabel, value =>
        {
            this.Settings.ArmourySort = value;
            app.ConfigChanged();
        }, 200 * app.Scale);

        ImGui.Dummy(ui.S(0, 4));
        Widgets.Text("Jobs to put first", Theme.Muted);
        var priority = this.Settings.PriorityJobs;
        if (priority.Count > 0)
        {
            ImGui.Text(string.Join(", then ", priority.Select(id => app.Jobs.TryGetValue(id, out var job) ? job.Abbreviation : "?")));
        }

        this.DrawJobButtons(
            job =>
            {
                if (!priority.Remove(job.Id))
                    priority.Add(job.Id);
                app.ConfigChanged();
            },
            job => priority.Contains(job.Id));
        Widgets.Wrapped("Click jobs in the order you care about them. This also decides the order within gear groups in your bags.", Theme.Faint);
    }

    private void DrawPreview()
    {
        var sections = app.Sections;
        if (sections.Count == 0)
        {
            ui.Empty(FontAwesomeIcon.HourglassHalf, "Reading your inventory", "This only takes a moment.");
            return;
        }

        this.DrawAreaTabs(sections);
        if (this.PickSection(sections) is not { } current)
        {
            ui.Empty(FontAwesomeIcon.HourglassHalf, "Not available right now", "The game may be sorting. If this stays, open the armoury chest once.");
            return;
        }

        if (ui.Chip("Now", null, !this.showResult, Theme.Accent))
            this.showResult = false;
        ImGui.SameLine(0, 2 * app.Scale);
        if (ui.Chip("After organizing", null, this.showResult, Theme.Accent))
            this.showResult = true;

        var bySource = current.Items.ToDictionary(i => i.Index, i => i.Stack);
        var shown = new ItemStack?[current.SlotCount];
        var groups = new int[current.SlotCount];
        for (var target = 0; target < current.SlotCount; target++)
        {
            var source = current.Arrangement.Sources[target];
            var position = this.showResult ? target : source;
            shown[position] = bySource.GetValueOrDefault(source);
            groups[position] = current.Arrangement.Groups[target];
        }

        using var scroll = ImRaii.Child("grid", Vector2.Zero);
        if (scroll)
            this.DrawGrid(shown, groups, current.IsInventory);
    }

    /// <summary>The switch between bags and armoury chest, each with the number of items that would move.</summary>
    private void DrawAreaTabs(IReadOnlyList<OrganizeSection> sections)
    {
        var spacing = 8 * app.Scale;
        var width = (ImGui.GetContentRegionAvail().X - spacing) / 2;
        void Tab(string id, FontAwesomeIcon icon, string label, bool armoury)
        {
            var moved = sections.Where(s => s.IsInventory != armoury).Sum(s => s.Moved);
            var active = this.showArmoury == armoury;
            if (ui.Button(id, icon, moved > 0 ? $"{label} ({moved})" : label, active ? Theme.Accent : null, width: width))
                this.showArmoury = armoury;
            if (moved > 0)
                ui.Tooltip($"{moved} {(moved == 1 ? "item" : "items")} will move here");
        }

        Tab("bags", FontAwesomeIcon.BoxOpen, "Inventory", armoury: false);
        ImGui.SameLine(0, spacing);
        Tab("armoury", FontAwesomeIcon.Tshirt, "Armoury chest", armoury: true);
    }

    /// <summary>The section to show. For the armoury chest this also draws one chip per section.</summary>
    private OrganizeSection? PickSection(IReadOnlyList<OrganizeSection> sections)
    {
        if (!this.showArmoury)
            return sections.FirstOrDefault(s => s.IsInventory);

        var armoury = sections.Where(s => !s.IsInventory).ToList();
        var current = armoury.Find(s => s.Name == this.armourySection) ?? armoury.FirstOrDefault();
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ui.S(2, 4));
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, ui.S(9, 4));
        foreach (var (index, option) in armoury.Index())
        {
            int? count = option.Moved > 0 ? option.Moved : null;
            if (index > 0)
            {
                ImGui.SameLine();
                if (ImGui.GetContentRegionAvail().X < ui.ChipWidth(option.Name, count))
                    ImGui.NewLine();
            }

            if (ui.Chip(option.Name, count, option == current, Theme.Accent))
            {
                this.armourySection = option.Name;
                current = option;
            }
        }

        return current;
    }

    private void DrawGrid(ItemStack?[] slots, int[] groups, bool isInventory)
    {
        const int columns = Organizer.Columns;
        const int rows = Organizer.PageSize / columns;
        var pages = (slots.Length + Organizer.PageSize - 1) / Organizer.PageSize;
        var gap = 3 * app.Scale;
        var pageGap = 18 * app.Scale;
        var label = ImGui.GetTextLineHeightWithSpacing();
        var region = ImGui.GetContentRegionAvail();

        // Two pages next to each other, as large as the space allows.
        var byWidth = ((region.X - pageGap) / 2 / columns) - gap;
        var byHeight = ((region.Y - ((label + pageGap) * 2)) / 2 / rows) - gap;
        var cell = Math.Clamp(Math.Min(byWidth, byHeight), 22 * app.Scale, 46 * app.Scale);
        var pageSize = new Vector2(((cell + gap) * columns) + pageGap, ((cell + gap) * rows) + label + pageGap);

        var origin = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        for (var page = 0; page < pages; page++)
        {
            var corner = origin + new Vector2(page % 2 * pageSize.X, page / 2 * pageSize.Y);
            var ignored = isInventory && this.Settings.IgnoredPages.Contains(page);
            draw.AddText(corner, Theme.Faint.U32(), ignored ? $"Page {page + 1}, left alone" : $"Page {page + 1}");
            for (var i = 0; i < Organizer.PageSize; i++)
            {
                var slot = (page * Organizer.PageSize) + i;
                if (slot >= slots.Length)
                    break;

                var min = corner + new Vector2(i % columns * (cell + gap), label + (i / columns * (cell + gap)));
                this.DrawCell(slots[slot], groups[slot], min, cell, ignored ? 0.45f : 1f);
            }
        }

        ImGui.Dummy(new Vector2(pageSize.X * 2, pageSize.Y * ((pages + 1) / 2)));
    }

    private void DrawCell(ItemStack? stack, int group, Vector2 min, float size, float alpha)
    {
        var draw = ImGui.GetWindowDrawList();
        var max = min + new Vector2(size);
        var rounding = 4 * app.Scale;
        draw.AddRectFilled(min, max, Theme.Panel.Fade(alpha).U32(), rounding);
        if (stack is null)
            return;

        app.DrawIcon(stack.Def.IconId, stack.IsHq, min, max, alpha);
        if (!this.showArmoury)
            draw.AddRect(min, max, Theme.ForGroup(group).Fade(alpha).U32(), rounding, ImDrawFlags.RoundCornersAll, 2 * app.Scale);
        else if (stack.Gearsets.Count > 0)
            draw.AddRect(min, max, Theme.Market.U32(), rounding, ImDrawFlags.RoundCornersAll, 2 * app.Scale);

        if (stack.Quantity > 1 && size >= 28 * app.Scale)
        {
            var text = stack.Quantity.ToString();
            var position = max - ImGui.CalcTextSize(text) - ui.S(3, 1);
            draw.AddText(position + Vector2.One, new Vector4(0, 0, 0, 0.9f).U32(), text);
            draw.AddText(position, Theme.Text.Fade(alpha).U32(), text);
        }

        if (!ImGui.IsWindowHovered() || !ImGui.IsMouseHoveringRect(min, max))
            return;

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(10, 8)).Push(ImGuiStyleVar.ItemSpacing, ui.S(8, 4));
        using var tooltip = ImRaii.Tooltip();
        ui.ItemName(stack.Def, stack.IsHq, stack.Quantity);
        if (stack.Def.IsGear)
            Widgets.Text($"Item level {stack.Def.ItemLevel}, {stack.Def.UiCategoryName}", Theme.Muted);
        if (!this.showArmoury)
            Widgets.Text(group >= 0 && group < this.Settings.Groups.Count ? this.Settings.Groups[group].Label(app.Jobs) : "In no group, goes last", Theme.ForGroup(group));
        if (stack.Gearsets.Count > 0)
            Widgets.Text($"Gear set {string.Join(", ", stack.Gearsets)}", Theme.Market);
    }

    private static string SortLabel(OrganizeSort sort) => sort switch
    {
        OrganizeSort.Gear => "Job",
        OrganizeSort.Category => "Category",
        OrganizeSort.Name => "Name",
        OrganizeSort.ItemLevel => "Item level",
        OrganizeSort.Quantity => "Quantity",
        _ => "Value",
    };

    private static string StartLabel(GroupStart start) => start switch
    {
        GroupStart.NewRow => "Starts on a new row",
        GroupStart.NewPage => "Starts on a new page",
        _ => "Follows right after the previous group",
    };
}
