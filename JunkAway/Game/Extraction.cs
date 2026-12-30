using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;

namespace JunkAway.Game;

/// <summary>Turning a full spiritbond into materia. The gear stays, and so does anything melded to it. Framework thread only.</summary>
internal static unsafe class Extraction
{
    /// <summary>"Materia Extraction", which the quest "Forging the Spirit" teaches.</summary>
    private const uint GeneralActionRow = 14;

    /// <summary>"Extract Materia", as it says in the menu of an item.</summary>
    private const uint MenuText = 4435;

    /// <summary>The game's event 0x390001. Its neighbors are desynthesis and aetherial reduction, so this number matters.</summary>
    private const ushort ExtractEntry = 1;

    private const string Dialog = "MaterializeDialog";

    public static bool IsUnlocked => Svc.Data.GetExcelSheet<GeneralAction>().GetRowOrDefault(GeneralActionRow) is { } row
        && Svc.UnlockState.IsGeneralActionUnlocked(row);

    /// <summary>Asks the game directly.</summary>
    public static void Begin(uint container, int slot) => EventFramework.Instance()->MaterializeItem(
        new EventId { ContentId = EventHandlerContent.Materialize, EntryId = ExtractEntry }, (InventoryType)container, (short)slot, 0);

    /// <summary>Opens the window that the item is in.</summary>
    public static void OpenWindow(uint container)
    {
        var agent = WindowOf(container);
        if (agent != null)
            agent->Show();
    }

    public static bool IsWindowOpen(uint container) => WindowOf(container) is var agent && agent != null && agent->IsAddonShown();

    public static void CloseWindow(uint container)
    {
        if (IsWindowOpen(container))
            WindowOf(container)->Hide();
    }

    /// <summary>Opens the menu that a right-click on the item opens.</summary>
    public static void OpenMenu(uint container, int slot)
    {
        if (IsWindowOpen(container))
            AgentInventoryContext.Instance()->OpenForItemSlot((InventoryType)container, slot, 0, WindowOf(container)->GetAddonId());
    }

    /// <summary>Picks "Extract Materia" from the open menu. Returns false when the game does not offer it.</summary>
    public static bool SelectInMenu() => GameUi.SelectContextEntry(MenuText);

    /// <summary>Says yes if the game asks whether to go ahead.</summary>
    public static void Confirm()
    {
        var addon = (AddonMaterializeDialog*)GameUi.Get(Dialog);
        if (addon != null)
            GameUi.Click(&addon->AtkUnitBase, addon->YesButton);
    }

    private static AgentInterface* WindowOf(uint container) => AgentModule.Instance()->GetAgentByInternalId(
        InventoryReader.Bags.Contains((InventoryType)container) ? AgentId.Inventory : AgentId.ArmouryBoard);
}
