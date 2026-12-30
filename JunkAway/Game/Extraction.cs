using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;

namespace JunkAway.Game;

/// <summary>Turning a full spiritbond into materia. The gear stays, and so does anything melded to it. Framework thread only.</summary>
internal static unsafe class Extraction
{
    /// <summary>"Forging the Spirit".</summary>
    private const uint UnlockQuest = 66174;

    /// <summary>The game's event 0x390001. Its neighbors are desynthesis and aetherial reduction, so this number matters.</summary>
    private const ushort ExtractEntry = 1;

    public static bool IsUnlocked => QuestManager.IsQuestComplete(UnlockQuest);

    public static void Begin(uint container, int slot) => EventFramework.Instance()->MaterializeItem(
        new EventId { ContentId = EventHandlerContent.Materialize, EntryId = ExtractEntry }, (InventoryType)container, (short)slot, 0);
}
