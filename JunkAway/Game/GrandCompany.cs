using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using JunkAway.Core;

namespace JunkAway.Game;

/// <summary>The expert delivery window of the player's Grand Company. Framework thread only.</summary>
internal static unsafe class GrandCompany
{
    public const string ListWindow = "GrandCompanySupplyList";
    public const string RewardWindow = "GrandCompanySupplyReward";

    /// <summary>"Do you really want to trade a high-quality item?" in the Addon sheet.</summary>
    public const uint HighQualityPrompt = 102434;

    /// <summary>Sergeant Second Class.</summary>
    private const int ExpertDeliveryRank = 6;

    /// <summary>Free Company actions raise the reward by up to this factor.</summary>
    private const double LargestBonus = 1.15;

    private const uint ExpertListNode = 24;
    private const int EntryCountValue = 6;
    private const int EntriesOffset = 0x288;
    private const int MaxEntries = 700;

    public static bool CanDeliver
    {
        get
        {
            var player = PlayerState.Instance();
            return player != null && player->GrandCompany != 0 && player->GetGrandCompanyRank() >= ExpertDeliveryRank;
        }
    }

    /// <summary>True while the expert delivery tab is showing.</summary>
    public static bool IsExpertDeliveryOpen
    {
        get
        {
            var addon = GameUi.Get(ListWindow);
            if (addon == null)
                return false;
            var list = addon->UldManager.SearchNodeById(ExpertListNode);
            return list != null && list->IsVisible();
        }
    }

    public static long Seals => InventoryManager.Instance()->GetCompanySeals(PlayerState.Instance()->GrandCompany);

    public static bool HasRoomFor(int seals) =>
        Seals + Math.Ceiling(seals * LargestBonus) <= InventoryManager.Instance()->GetMaxCompanySeals(PlayerState.Instance()->GrandCompany);

    /// <summary>
    /// Item ids in the order in which the window lists them. Null when the window is closed, still loading, or when the contents do not
    /// look exactly as expected. That happens if a patch changes the window, and handing something in by its position would then be a gamble.
    /// </summary>
    public static List<uint>? ReadOffers(Func<uint, ItemDef?> find)
    {
        if (!IsExpertDeliveryOpen)
            return null;

        var addon = GameUi.Get(ListWindow);
        if (addon->AtkValuesCount <= EntryCountValue)
            return null;

        var count = addon->AtkValues[EntryCountValue].UInt;
        var entries = *(Entry**)((byte*)addon + EntriesOffset);
        if (count > MaxEntries || (entries == null && count > 0))
            return null;

        var result = new List<uint>();
        for (var i = 0; i < count; i++)
        {
            if (find(entries[i].ItemId % ItemRules.HqOffset) is not { CanBeDelivered: true } def || entries[i].Seals != def.ExpertDeliverySeals)
            {
                Svc.Log.Warning($"Unexpected delivery entry {i} of {count}: item {entries[i].ItemId}, {entries[i].Seals} seals");
                return null;
            }

            result.Add(def.Id);
        }

        return result;
    }

    /// <summary>Opens the reward window for an entry. Nothing is handed over until that window is confirmed.</summary>
    public static void Select(int index)
    {
        var addon = GameUi.Get(ListWindow);
        if (addon == null)
            return;

        var values = stackalloc AtkValue[3];
        values[0] = new AtkValue { Type = AtkValueType.Int, Int = 1 };
        values[1] = new AtkValue { Type = AtkValueType.Int, Int = index };
        values[2] = default;
        addon->FireCallback(3, values, true);
    }

    /// <summary>Presses the deliver button. Returns false while that is not possible yet.</summary>
    public static bool Deliver()
    {
        var addon = (AddonGrandCompanySupplyReward*)GameUi.Get(RewardWindow);
        return addon != null && GameUi.Click(&addon->AtkUnitBase, addon->DeliverButton);
    }

    /// <summary>One line of the list, as the window keeps it. Differs from the agent's own copy.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x98)]
    private struct Entry
    {
        [FieldOffset(0x78)]
        public int Seals;

        [FieldOffset(0x84)]
        public uint ItemId;
    }
}
