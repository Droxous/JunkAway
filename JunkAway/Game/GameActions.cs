using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using JunkAway.Core;

namespace JunkAway.Game;

internal enum VendorSource
{
    None,
    Shop,
    Retainer,
}

/// <summary>
/// Everything that changes the inventory. Each method triggers the handler that the game itself runs for the matching
/// context menu entry, so all of the game's own checks stay in effect. Framework thread only.
/// </summary>
internal static unsafe class GameActions
{
    public const int RetainerMarketSlots = 20;

    // Values of the context menu entries registered by AgentRetainer.
    private const ulong RetainerRetrieve = 0;
    private const ulong RetainerEntrust = 1;
    private const ulong RetainerPutUpForSale = 2;
    private const ulong RetainerEntrustQuantity = 4;
    private const ulong RetainerSellToVendor = 5;

    /// <summary>Where a vendor sale would go through right now.</summary>
    public static VendorSource VendorSource
    {
        get
        {
            if (GameUi.IsOpen("Shop") && ActiveShop() != null)
                return VendorSource.Shop;
            if (GameUi.IsOpen("InventoryRetainer") || GameUi.IsOpen("InventoryRetainerLarge"))
                return AgentRetainer.Instance()->IsAgentActive() ? VendorSource.Retainer : VendorSource.None;
            return VendorSource.None;
        }
    }

    public static void SellToVendor(uint container, int slot)
    {
        switch (VendorSource)
        {
            case VendorSource.Shop:
                var handler = &ActiveShop()->InventoryContextEvent;
                handler->HandleCallback((uint)slot, (InventoryType)container, 0, RegisteredParameter(handler));
                break;
            case VendorSource.Retainer:
                AgentRetainer.Instance()->InventoryContextEvent.HandleCallback((uint)slot, (InventoryType)container, 0, RetainerSellToVendor);
                break;
        }
    }

    /// <summary>True while a previous sale is still on its way.</summary>
    public static bool IsVendorBusy
    {
        get
        {
            var shop = CurrentTransactionHandler();
            return shop != null && (shop->StartingSell || shop->WaitingForTransactionToFinish);
        }
    }

    /// <summary>True when the game wants the player to confirm the current sale.</summary>
    public static bool IsVendorAskingForConfirmation
    {
        get
        {
            var shop = CurrentTransactionHandler();
            return shop != null && shop->WaitingForSellConfirm;
        }
    }

    /// <summary>Opens the game's discard prompt. Nothing is lost until that prompt is confirmed.</summary>
    public static void BeginDiscard(uint container, int slot)
    {
        var item = InventoryManager.Instance()->GetInventorySlot((InventoryType)container, slot);
        if (item != null)
            AgentInventoryContext.Instance()->DiscardItem(item, (InventoryType)container, slot, 0);
    }

    /// <summary>Opens the price window for an item. Nothing is listed until that window is confirmed.</summary>
    public static void BeginListing(uint container, int slot) =>
        AgentRetainer.Instance()->InventoryContextEvent.HandleCallback((uint)slot, (InventoryType)container, 0, RetainerPutUpForSale);

    /// <summary>What the price window is currently about to submit.</summary>
    public static (uint Container, int Slot, int UnitPrice, int Quantity) PendingListing
    {
        get
        {
            var agent = AgentRetainer.Instance();
            return ((uint)agent->SellItemInventoryType, agent->SellItemInventorySlot, agent->SellItemUnitPrice, agent->SellItemQuantity);
        }
    }

    public static int UsedRetainerMarketSlots
    {
        get
        {
            var container = InventoryManager.Instance()->GetInventoryContainer(InventoryType.RetainerMarket);
            if (container == null || !container->IsLoaded)
                return RetainerMarketSlots;

            var used = 0;
            for (var i = 0; i < container->Size; i++)
            {
                var item = container->GetInventorySlot(i);
                if (item != null && item->ItemId != 0)
                    used++;
            }

            return used;
        }
    }

    /// <summary>Market slots of the open retainer, in the order in which its sales window shows them.</summary>
    public static List<int> ReadSalesList()
    {
        var agent = AgentRetainer.Instance();
        var result = new List<int>();
        for (var i = 0; i < Math.Clamp(agent->SellListEntryCount, 0, RetainerMarketSlots); i++)
            result.Add(agent->SellListEntries[i].InventorySlot);
        return result;
    }

    public static int RetainerMarketPrice(int slot) =>
        (int)Math.Min(InventoryManager.Instance()->GetRetainerMarketPrice((short)slot), PriceAdvisor.MaxUnitPrice);

    public static List<(uint Index, string Name, int Listings)> ReadRetainers()
    {
        var result = new List<(uint, string, int)>();
        var manager = RetainerManager.Instance();
        if (manager == null || !manager->IsReady)
            return result;

        for (uint i = 0; i < manager->GetRetainerCount(); i++)
        {
            var retainer = manager->GetRetainerBySortedIndex(i);
            if (retainer != null && retainer->RetainerId != 0 && retainer->Available)
                result.Add((i, retainer->NameString, retainer->MarketItemCount));
        }

        return result;
    }

    /// <summary>Retainers that can be called. Empty until the game has been asked for them.</summary>
    public static List<ulong> ReadAvailableRetainerIds()
    {
        var result = new List<ulong>();
        var manager = RetainerManager.Instance();
        if (manager == null || !manager->IsReady)
            return result;

        for (uint i = 0; i < manager->GetRetainerCount(); i++)
        {
            var retainer = manager->GetRetainerBySortedIndex(i);
            if (retainer != null && retainer->RetainerId != 0 && retainer->Available)
                result.Add(retainer->RetainerId);
        }

        return result;
    }

    /// <summary>The retainer that was called last.</summary>
    public static (ulong Id, string Name, int Listings)? ActiveRetainer
    {
        get
        {
            var manager = RetainerManager.Instance();
            var retainer = manager == null || !manager->IsReady ? null : manager->GetActiveRetainer();
            return retainer == null || retainer->RetainerId == 0 ? null : (retainer->RetainerId, retainer->NameString, retainer->MarketItemCount);
        }
    }

    /// <summary>What the open retainer has for sale, or null while that has not been loaded.</summary>
    public static List<ListedItem>? ReadListings()
    {
        var container = InventoryManager.Instance()->GetInventoryContainer(InventoryType.RetainerMarket);
        if (container == null || !container->IsLoaded)
            return null;

        var result = new List<ListedItem>();
        for (var i = 0; i < container->Size; i++)
        {
            var item = container->GetInventorySlot(i);
            if (item != null && item->ItemId != 0)
                result.Add(new ListedItem(item->ItemId, item->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality), item->Quantity, RetainerMarketPrice(i)));
        }

        return result;
    }

    public static HashSet<ulong> ReadOwnRetainerIds()
    {
        var ids = new HashSet<ulong>();
        foreach (ref var retainer in RetainerManager.Instance()->Retainers)
        {
            if (retainer.RetainerId != 0)
                ids.Add(retainer.RetainerId);
        }

        return ids;
    }

    public static long Gil => InventoryManager.Instance()->GetGil();

    /// <summary>Moves an item to another slot, or onto a stack of the same item.</summary>
    public static void Move(uint fromContainer, int fromSlot, uint toContainer, int toSlot) =>
        InventoryManager.Instance()->MoveItemSlot((InventoryType)fromContainer, (ushort)fromSlot, (InventoryType)toContainer, (ushort)toSlot, true);

    /// <summary>Moves part of a stack into a free bag slot of the game's choosing.</summary>
    public static void Split(uint container, int slot, int quantity) =>
        InventoryManager.Instance()->SplitItem((InventoryType)container, (ushort)slot, quantity);

    /// <summary>Gives a stack to the open retainer. When asking for a quantity, the game opens a window for it.</summary>
    public static void EntrustToRetainer(uint container, int slot, bool askQuantity) => AgentRetainer.Instance()->InventoryContextEvent.HandleCallback(
        (uint)slot, (InventoryType)container, 0, askQuantity ? RetainerEntrustQuantity : RetainerEntrust);

    /// <summary>Takes a whole stack back from the open retainer. The game picks the slot.</summary>
    public static void RetrieveFromRetainer(uint container, int slot) =>
        AgentRetainer.Instance()->InventoryContextEvent.HandleCallback((uint)slot, (InventoryType)container, 0, RetainerRetrieve);

    private static ShopEventHandler* ActiveShop()
    {
        var proxy = ShopEventHandler.AgentProxy.Instance();
        return proxy == null ? null : proxy->Handler;
    }

    private static ShopEventHandler* CurrentTransactionHandler() => VendorSource switch
    {
        VendorSource.Shop => ActiveShop(),
        VendorSource.Retainer => AgentRetainer.Instance()->ShopEventHandler,
        _ => null,
    };

    /// <summary>Looks up the parameter that a shop registered with its "Sell" context menu entry.</summary>
    private static ulong RegisteredParameter(AgentInventoryContext.InventoryContextEvent* handler)
    {
        const int entryCount = 32;
        var entries = AgentInventoryContext.Instance()->ContextCallbackInfos;
        for (var i = 0; entries != null && i < entryCount; i++)
        {
            if (entries[i].Handler == handler)
                return entries[i].CallbackParam;
        }

        return 0;
    }
}
