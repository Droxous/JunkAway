using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace JunkAway.Game;

/// <summary>Retainer inventories and the chocobo saddlebag. Framework thread only.</summary>
internal static unsafe class StorageAccess
{
    public const string SaddlebagWindow = "InventoryBuddy";

    public static readonly InventoryType[] RetainerPages =
    [
        InventoryType.RetainerPage1, InventoryType.RetainerPage2, InventoryType.RetainerPage3, InventoryType.RetainerPage4,
        InventoryType.RetainerPage5, InventoryType.RetainerPage6, InventoryType.RetainerPage7,
    ];

    public static IReadOnlyList<InventoryType> Saddlebags => PlayerState.Instance()->HasPremiumSaddlebag
        ? [InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2]
        : [InventoryType.SaddleBag1, InventoryType.SaddleBag2];

    public static bool IsStorage(InventoryType type) =>
        RetainerPages.Contains(type)
        || type is InventoryType.SaddleBag1 or InventoryType.SaddleBag2 or InventoryType.PremiumSaddleBag1 or InventoryType.PremiumSaddleBag2;

    public static bool IsRetainerOpen =>
        (GameUi.IsOpen("InventoryRetainer") || GameUi.IsOpen("InventoryRetainerLarge")) && AgentRetainer.Instance()->IsAgentActive();

    public static bool IsSaddlebagOpen => GameUi.IsOpen(SaddlebagWindow);

    public static bool IsLoaded(IReadOnlyList<InventoryType> containers) => containers.All(type => InventoryReader.SizeOf(type) > 0);

    /// <summary>Returns to the retainer's menu.</summary>
    public static void CloseRetainer() => AgentRetainer.Instance()->Hide();
}
