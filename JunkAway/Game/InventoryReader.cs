using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using JunkAway.Core;
using Lumina.Excel.Sheets;

namespace JunkAway.Game;

/// <summary>Reads bags, armoury chest and gear sets. Framework thread only.</summary>
internal sealed unsafe class InventoryReader(ItemCatalog catalog, Configuration config)
{
    private const int GearsetCount = 100;

    public static readonly InventoryType[] Bags =
        [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    public static readonly InventoryType[] Armoury =
    [
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead, InventoryType.ArmoryBody,
        InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets, InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings, InventoryType.ArmorySoulCrystal,
    ];

    /// <summary>Gear set names by item id, with the high quality offset where it applies.</summary>
    private readonly Dictionary<uint, List<string>> gearsetItems = [];

    private bool gameCheckAvailable = true;

    public IReadOnlyList<GearsetInfo> Gearsets { get; private set; } = [];

    /// <summary>False until the character's inventory and gear sets have been received.</summary>
    public static bool IsReady
    {
        get
        {
            if (!Svc.ClientState.IsLoggedIn || !Svc.PlayerState.IsLoaded || RaptureGearsetModule.Instance() == null)
                return false;

            var manager = InventoryManager.Instance();
            if (manager == null)
                return false;

            foreach (var type in Bags)
            {
                var bag = manager->GetInventoryContainer(type);
                if (bag == null || !bag->IsLoaded)
                    return false;
            }

            return true;
        }
    }

    public List<ItemStack> ReadAll(bool includeArmoury) => this.Read(includeArmoury ? [.. Bags, .. Armoury] : Bags);

    public List<ItemStack> Read(IEnumerable<InventoryType> containers)
    {
        this.RefreshGearsets();
        var stacks = new List<ItemStack>();
        foreach (var type in containers)
        {
            var size = SizeOf(type);
            for (var slot = 0; slot < size; slot++)
            {
                if (this.ReadSlotCore(type, slot) is { } stack)
                    stacks.Add(stack);
            }
        }

        return stacks;
    }

    /// <summary>Reads one slot with up-to-date gear set information.</summary>
    public ItemStack? ReadSlot(uint container, int slot)
    {
        this.RefreshGearsets();
        return this.ReadSlotCore((InventoryType)container, slot);
    }

    public static int SizeOf(InventoryType type)
    {
        var container = InventoryManager.Instance()->GetInventoryContainer(type);
        return container == null || !container->IsLoaded ? 0 : container->Size;
    }

    /// <summary>Item id and quantity of a slot, without any further lookups.</summary>
    public static (uint ItemId, int Quantity) Peek(uint container, int slot)
    {
        var item = InventoryManager.Instance()->GetInventorySlot((InventoryType)container, slot);
        return item == null ? (0, 0) : (item->ItemId, item->Quantity);
    }

    /// <summary>Units of an item in bags and armoury chest, whatever their quality.</summary>
    public static int CountOf(uint itemId)
    {
        var count = 0;
        foreach (var type in Bags.Concat(Armoury))
        {
            for (var slot = 0; slot < SizeOf(type); slot++)
            {
                var (id, quantity) = Peek((uint)type, slot);
                if (id == itemId)
                    count += quantity;
            }
        }

        return count;
    }

    /// <summary>Units of everything in the bags and of all crystals, whatever their quality.</summary>
    public static Dictionary<uint, int> CountAll()
    {
        var counts = new Dictionary<uint, int>();
        foreach (var type in Bags.Append(InventoryType.Crystals))
        {
            for (var slot = 0; slot < SizeOf(type); slot++)
            {
                var (id, quantity) = Peek((uint)type, slot);
                if (id != 0)
                    counts[id] = counts.GetValueOrDefault(id) + quantity;
            }
        }

        return counts;
    }

    public static List<(uint Container, int Slot)> FreeBagSlots() => FreeSlots(Bags);

    public static List<(uint Container, int Slot)> FreeSlots(IEnumerable<InventoryType> containers) => containers
        .SelectMany(type => Enumerable.Range(0, SizeOf(type)).Select(slot => ((uint)type, slot)))
        .Where(s => Peek(s.Item1, s.slot).ItemId == 0)
        .ToList();

    public static BagArea AreaOf(InventoryType type) => type switch
    {
        InventoryType.EquippedItems => BagArea.Equipped,
        >= InventoryType.Inventory1 and <= InventoryType.Inventory4 => BagArea.Inventory,
        _ when StorageAccess.IsStorage(type) => BagArea.Storage,
        _ => BagArea.Armoury,
    };

    /// <summary>The armoury section a piece of gear belongs to.</summary>
    public static InventoryType? ArmourySectionOf(GearSlot slot) => slot switch
    {
        GearSlot.MainHand => InventoryType.ArmoryMainHand,
        GearSlot.OffHand => InventoryType.ArmoryOffHand,
        GearSlot.Head => InventoryType.ArmoryHead,
        GearSlot.Body => InventoryType.ArmoryBody,
        GearSlot.Hands => InventoryType.ArmoryHands,
        GearSlot.Legs => InventoryType.ArmoryLegs,
        GearSlot.Feet => InventoryType.ArmoryFeets,
        GearSlot.Ears => InventoryType.ArmoryEar,
        GearSlot.Neck => InventoryType.ArmoryNeck,
        GearSlot.Wrists => InventoryType.ArmoryWrist,
        GearSlot.Ring => InventoryType.ArmoryRings,
        GearSlot.SoulCrystal => InventoryType.ArmorySoulCrystal,
        _ => null,
    };

    private ItemStack? ReadSlotCore(InventoryType type, int slot)
    {
        var item = InventoryManager.Instance()->GetInventorySlot(type, slot);
        if (item == null || item->ItemId == 0 || catalog.Get(item->ItemId) is not { } def)
            return null;

        var hq = item->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality);
        var collectable = item->Flags.HasFlag(InventoryItem.ItemFlags.Collectable);
        var materia = 0;
        foreach (var id in item->Materia)
        {
            if (id != 0)
                materia++;
        }

        return new ItemStack
        {
            Def = def,
            Area = AreaOf(type),
            Container = (uint)type,
            Slot = slot,
            Quantity = item->Quantity,
            IsHq = hq,
            IsCollectable = collectable,
            MateriaCount = materia,
            Spiritbond = collectable ? 0 : item->SpiritbondOrCollectability,
            Condition = item->Condition,
            Personalized = item->GlamourId != 0
                || item->Stains[0] != 0
                || item->Stains[1] != 0
                || item->Flags.HasFlag(InventoryItem.ItemFlags.CompanyCrestApplied),
            Gearsets = def.Slot is null ? [] : this.GearsetsOf(item, def.Id, hq),
            Unlearned = IsUnlearned(def.Id),
        };
    }

    private IReadOnlyList<string> GearsetsOf(InventoryItem* item, uint itemId, bool hq)
    {
        var exact = this.gearsetItems.GetValueOrDefault(ItemRules.Key(itemId, hq));
        var other = config.Cleanup.ProtectGearsetAnyQuality ? this.gearsetItems.GetValueOrDefault(ItemRules.Key(itemId, !hq)) : null;
        if (exact is not null || other is not null)
            return [.. (exact ?? []).Union(other ?? [])];

        // Second opinion: the check behind the gear set mark on the game's own item icons.
        if (this.gameCheckAvailable)
        {
            try
            {
                if (RaptureGearsetModule.Instance()->IsItemRegisteredToGearset(item))
                    return ["(marked by the game)"];
            }
            catch (Exception ex)
            {
                this.gameCheckAvailable = false;
                Svc.Log.Warning(ex, "The game's gear set check is unavailable, relying on gear set contents only");
            }
        }

        return [];
    }

    private static bool IsUnlearned(uint itemId) =>
        Svc.Data.GetExcelSheet<Item>().GetRowOrDefault(itemId) is { } row
        && Svc.UnlockState.IsItemUnlockable(row)
        && !Svc.UnlockState.IsItemUnlocked(row);

    private void RefreshGearsets()
    {
        this.gearsetItems.Clear();
        var gearsets = new List<GearsetInfo>();
        var module = RaptureGearsetModule.Instance();
        for (var i = 0; i < GearsetCount; i++)
        {
            if (!module->IsValidGearset(i))
                continue;

            var entry = module->GetGearset(i);
            if (entry == null)
                continue;

            var name = entry->NameString;
            var levels = new Dictionary<GearSlot, int>();
            var items = new List<ItemDef>();
            for (var index = 0; index < entry->Items.Length; index++)
            {
                var id = entry->Items[index].ItemId;
                if (id == 0)
                    continue;

                if (!this.gearsetItems.TryGetValue(id, out var names))
                    this.gearsetItems[id] = names = [];
                if (!names.Contains(name))
                    names.Add(name);

                // Both ring positions share a slot. The weaker ring is the one an upgrade would replace.
                var slot = index == (int)GearSlot.Ring + 1 ? GearSlot.Ring : (GearSlot)index;
                var def = catalog.Get(ItemRules.Split(id).ItemId);
                if (def is not null)
                    items.Add(def);
                var level = def?.ItemLevel ?? 0;
                levels[slot] = levels.TryGetValue(slot, out var current) ? Math.Min(current, level) : level;
            }

            gearsets.Add(new GearsetInfo(name, entry->ClassJob, entry->ItemLevel, levels) { Items = items });
        }

        this.Gearsets = gearsets;
    }
}
