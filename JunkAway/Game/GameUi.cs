using System.Text;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;

namespace JunkAway.Game;

/// <summary>Small helpers around native windows. Framework thread only.</summary>
internal static unsafe class GameUi
{
    /// <summary>The state flags the game sets on a click that advances dialogue.</summary>
    private const byte DialogueClickFlags = 132;

    public static AtkUnitBase* Get(string name)
    {
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null)
            return null;

        var addon = manager->GetAddonByName(name);
        return addon != null && addon->IsVisible && addon->IsReady && addon->UldManager.LoadedState == AtkLoadState.Loaded ? addon : null;
    }

    public static bool IsOpen(string name) => Get(name) != null;

    /// <summary>Reports a user interaction to a window, the same way its own buttons do.</summary>
    public static bool Send(string name, params ReadOnlySpan<int> arguments)
    {
        var addon = Get(name);
        if (addon == null)
            return false;

        var values = stackalloc AtkValue[arguments.Length];
        for (var i = 0; i < arguments.Length; i++)
            values[i] = new AtkValue { Type = AtkValueType.Int, Int = arguments[i] };
        addon->FireCallback((uint)arguments.Length, values, true);
        return true;
    }

    public static bool Close(string name)
    {
        var addon = Get(name);
        if (addon == null)
            return false;
        addon->Close(true);
        return true;
    }

    /// <summary>Presses a button of a window. Returns false when it is disabled.</summary>
    public static bool Click(AtkUnitBase* addon, AtkComponentButton* button)
    {
        if (button == null || !button->IsEnabled || button->OwnerNode == null)
            return false;

        var click = button->OwnerNode->AtkResNode.AtkEventManager.Event;
        if (click == null)
            return false;
        addon->ReceiveEvent(click->State.EventType, (int)click->Param, click);
        return true;
    }

    public static bool SelectRetainer(uint index)
    {
        var addon = Get("RetainerList");
        if (addon == null)
            return false;

        var values = stackalloc AtkValue[4];
        values[0] = new AtkValue { Type = AtkValueType.Int, Int = 2 };
        values[1] = new AtkValue { Type = AtkValueType.UInt, UInt = index };
        values[2] = default;
        values[3] = default;
        return addon->FireCallback(4, values, true);
    }

    /// <summary>Opens the context menu of a row in the retainer's sales window.</summary>
    public static bool OpenSalesListMenu(int index) => Send("RetainerSellList", 0, index, 1);

    /// <summary>Picks "Adjust Price" from the open context menu, if it is there.</summary>
    public static bool SelectAdjustPrice() => SelectContextEntry(959);

    /// <summary>Picks the entry of the open context menu that carries the given Addon sheet text, if it is there.</summary>
    public static bool SelectContextEntry(uint addonTextRow)
    {
        const int firstName = 8;

        var addon = Get("ContextMenu");
        if (addon == null || addon->AtkValuesCount <= firstName)
            return false;

        var wanted = Svc.Data.GetExcelSheet<Addon>().GetRow(addonTextRow).Text.ExtractText().Trim();
        var count = Math.Min(addon->AtkValues[0].UInt, addon->AtkValuesCount - (uint)firstName);
        for (var i = 0; i < count; i++)
        {
            var value = addon->AtkValues[firstName + i];
            if (value.Type is not (AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString) || value.String.Value == null)
                continue;
            if (string.Equals(value.String.ExtractText().Trim(), wanted, StringComparison.OrdinalIgnoreCase))
                return Send("ContextMenu", 0, i, 0, 0, 0);
        }

        return false;
    }

    public static bool AdvanceDialogue()
    {
        var addon = Get("Talk");
        if (addon == null)
            return false;

        var atkEvent = new AtkEvent
        {
            Listener = (AtkEventListener*)addon,
            Target = &AtkStage.Instance()->AtkEventTarget,
            State = new AtkEventState { StateFlags = (AtkEventStateFlags)DialogueClickFlags },
        };
        var data = default(AtkEventData);
        addon->ReceiveEvent(AtkEventType.MouseDown, 0, &atkEvent, &data);
        addon->ReceiveEvent(AtkEventType.MouseClick, 0, &atkEvent, &data);
        addon->ReceiveEvent(AtkEventType.MouseUp, 0, &atkEvent, &data);
        return true;
    }

    /// <summary>Picks the entry of an open selection menu that is made from the given Addon sheet text.</summary>
    public static bool SelectMenuEntry(uint addonTextRow)
    {
        var addon = (AddonSelectString*)Get("SelectString");
        if (addon == null)
            return false;

        ref var menu = ref addon->PopupMenu.PopupMenu;
        for (var i = 0; i < menu.EntryCount; i++)
        {
            if (MatchesTemplate(menu.EntryNames[i].ExtractText(), addonTextRow))
                return Send("SelectString", i);
        }

        return false;
    }

    /// <summary>
    /// Answers yes, provided the prompt is made from one of the given Addon sheet texts and the game allows confirming right away.
    /// </summary>
    public static YesNoResult ConfirmPrompt(params ReadOnlySpan<uint> addonTextRows)
    {
        var addon = (AddonSelectYesno*)Get("SelectYesno");
        if (addon == null || addon->PromptText == null)
            return YesNoResult.NotOpen;

        if (addonTextRows.Length > 0)
        {
            var prompt = addon->PromptText->NodeText.ExtractText();
            var matches = false;
            foreach (var row in addonTextRows)
                matches |= MatchesTemplate(prompt, row);
            if (!matches)
                return YesNoResult.Unexpected;
        }

        if (addon->YesButton == null || !addon->YesButton->IsEnabled)
            return YesNoResult.Unexpected;

        Send("SelectYesno", 0);
        return YesNoResult.Confirmed;
    }

    public static void DeclinePrompt() => Send("SelectYesno", 1);

    /// <summary>Names of all visible windows, for reports about something that went wrong.</summary>
    public static List<string> VisibleWindows()
    {
        var names = new List<string>();
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null)
            return names;

        ref var units = ref manager->AllLoadedUnitsList;
        for (var i = 0; i < units.Count; i++)
        {
            var addon = units.Entries[i].Value;

            // Names that start like this belong to the permanent interface.
            if (addon != null && addon->IsVisible && addon->NameString is var name && !name.StartsWith('_'))
                names.Add(name);
        }

        return names;
    }

    /// <summary>True while the character is in a state in which inventory actions must not be attempted.</summary>
    public static bool IsBusy =>
        Svc.Condition[ConditionFlag.InCombat]
        || Svc.Condition[ConditionFlag.BetweenAreas]
        || Svc.Condition[ConditionFlag.BetweenAreas51]
        || Svc.Condition[ConditionFlag.LoggingOut]
        || Svc.Condition[ConditionFlag.TradeOpen]
        || Svc.Condition[ConditionFlag.Crafting]
        || Svc.Condition[ConditionFlag.Gathering]
        || Svc.Condition[ConditionFlag.WatchingCutscene]
        || Svc.Condition[ConditionFlag.OccupiedInCutSceneEvent];

    /// <summary>Checks that all fixed parts of a sheet text appear in the prompt in order, whatever the client language.</summary>
    private static bool MatchesTemplate(string prompt, uint addonTextRow)
    {
        var text = Svc.Data.GetExcelSheet<Addon>().GetRow(addonTextRow).Text;
        var position = 0;
        var found = false;
        foreach (var payload in text)
        {
            if (payload.Type != ReadOnlySePayloadType.Text)
                continue;

            var part = Encoding.UTF8.GetString(payload.Body.Span).Trim();
            if (part.Length == 0)
                continue;

            var index = prompt.IndexOf(part, position, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                return false;
            position = index + part.Length;
            found = true;
        }

        return found;
    }
}

internal enum YesNoResult
{
    NotOpen,
    Confirmed,
    Unexpected,
}
