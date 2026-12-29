using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using JunkAway.Core;

namespace JunkAway.Game;

/// <summary>Breaking gear down for materials. Framework thread only.</summary>
internal static unsafe class Desynthesis
{
    /// <summary>One desynthesis can yield this many different items.</summary>
    public const int BagSlotsNeeded = 3;

    /// <summary>"Gone to Pieces".</summary>
    private const uint UnlockQuest = 65688;

    private const int RequiredLevel = 30;
    private const uint FirstCrafter = 8;
    private const uint LastCrafter = 15;

    /// <summary>Skill of every crafter who can already desynthesize.</summary>
    public static Dictionary<uint, float> ReadSkills(IReadOnlyDictionary<uint, JobInfo> jobs)
    {
        var skills = new Dictionary<uint, float>();
        if (PlayerState.Instance() == null || !QuestManager.IsQuestComplete(UnlockQuest))
            return skills;

        for (var job = FirstCrafter; job <= LastCrafter; job++)
        {
            if (jobs.TryGetValue(job, out var info) && info.Level >= RequiredLevel)
                skills[job] = PlayerState.Instance()->GetDesynthesisLevel(job);
        }

        return skills;
    }

    /// <summary>True while the character is doing something that does not go together with desynthesis.</summary>
    public static bool IsBlocked =>
        Svc.Condition[ConditionFlag.Mounted]
        || Svc.Condition[ConditionFlag.Casting]
        || Svc.Condition[ConditionFlag.Occupied]
        || Svc.Condition[ConditionFlag.OccupiedInEvent]
        || Svc.Condition[ConditionFlag.OccupiedInQuestEvent]
        || Svc.Condition[ConditionFlag.OccupiedSummoningBell]
        || IsWorking;

    public static bool IsWorking => Svc.Condition[ConditionFlag.Occupied39];

    /// <summary>Opens the desynthesis window for an item. Nothing happens to it until <see cref="Confirm"/>.</summary>
    public static void Begin(uint container, int slot)
    {
        var item = InventoryManager.Instance()->GetInventorySlot((InventoryType)container, slot);
        if (item != null && item->ItemId != 0)
            AgentSalvage.Instance()->SalvageItem(item);
    }

    /// <summary>The slot that the game is about to desynthesize.</summary>
    public static (uint Container, int Slot) Pending
    {
        get
        {
            ref var item = ref AgentSalvage.Instance()->DesynthItemSlot;
            return item.IsSymbolic ? (item.LinkedInventoryType, item.LinkedItemSlot) : ((uint)item.Container, item.Slot);
        }
    }

    public static void Confirm()
    {
        var values = stackalloc AtkValue[2];
        values[0] = new AtkValue { Type = AtkValueType.Int, Int = 0 };
        values[1] = new AtkValue { Type = AtkValueType.Bool, Byte = 1 };
        var result = default(AtkValue);
        AgentSalvage.Instance()->AgentInterface.ReceiveEvent(&result, values, 2, 1);
    }

    public static void CloseWindows()
    {
        GameUi.Close("SalvageDialog");
        GameUi.Close("SalvageResult");
        GameUi.Close("SalvageAutoDialog");
    }
}
