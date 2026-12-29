using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using JunkAway.Core;

namespace JunkAway.Game;

/// <summary>
/// Reads and writes the order in which the client displays items. The order lives purely on the client, so rearranging
/// never moves an item on the server and cannot lose anything. Framework thread only.
/// </summary>
internal static unsafe class ItemOrder
{
    private const int SortIdle = -1;

    /// <summary>For every display position, the container and slot shown there. Null while unavailable or being sorted by the game.</summary>
    public static (uint Container, int Slot)[]? Read(InventoryType type)
    {
        var sorter = SorterFor(type);
        if (sorter == null || sorter->ItemsPerPage <= 0 || sorter->SortFunctionIndex != SortIdle)
            return null;

        var result = new (uint, int)[sorter->Items.Count];
        for (var i = 0; i < result.Length; i++)
        {
            var entry = sorter->Items[i].Value;
            if (entry == null)
                return null;
            result[i] = ((uint)sorter->InventoryType + entry->Page, entry->Slot);
        }

        return result;
    }

    /// <summary>Shows at every position what is currently shown at the given source position.</summary>
    public static bool Apply(InventoryType type, IReadOnlyList<int> sources)
    {
        var sorter = SorterFor(type);
        if (sorter == null || sorter->SortFunctionIndex != SortIdle || sorter->Items.Count != sources.Count || !Organizer.IsPermutation(sources))
            return false;

        var before = new ItemOrderModuleSorterItemEntry[sources.Count];
        for (var i = 0; i < before.Length; i++)
        {
            if (sorter->Items[i].Value == null)
                return false;
            before[i] = *sorter->Items[i].Value;
        }

        for (var i = 0; i < before.Length; i++)
            *sorter->Items[i].Value = before[sources[i]];

        ItemOrderModule.Instance()->HasChanges = true;
        RaptureAtkModule.Instance()->AgentUpdateFlag |= RaptureAtkModule.AgentUpdateFlags.InventoryUpdate;
        return true;
    }

    private static ItemOrderModuleSorter* SorterFor(InventoryType type)
    {
        var module = ItemOrderModule.Instance();
        if (module == null)
            return null;

        return type switch
        {
            InventoryType.Inventory1 => module->InventorySorter,
            InventoryType.ArmoryMainHand => module->ArmouryMainHandSorter,
            InventoryType.ArmoryOffHand => module->ArmouryOffHandSorter,
            InventoryType.ArmoryHead => module->ArmouryHeadSorter,
            InventoryType.ArmoryBody => module->ArmouryBodySorter,
            InventoryType.ArmoryHands => module->ArmouryHandsSorter,
            InventoryType.ArmoryLegs => module->ArmouryLegsSorter,
            InventoryType.ArmoryFeets => module->ArmouryFeetSorter,
            InventoryType.ArmoryEar => module->ArmouryEarsSorter,
            InventoryType.ArmoryNeck => module->ArmouryNeckSorter,
            InventoryType.ArmoryWrist => module->ArmouryWristsSorter,
            InventoryType.ArmoryRings => module->ArmouryRingsSorter,
            InventoryType.ArmorySoulCrystal => module->ArmourySoulCrystalSorter,
            _ => null,
        };
    }
}
