using System.Numerics;
using JunkAway.Core;
using JunkAway.Services;

namespace JunkAway;

/// <summary>Progress of the current run, or outcome of the last one.</summary>
internal sealed record RunView(string Title, string Status, int Done, int Skipped, int Total, long Gil, bool Practice, bool IsRunning, bool IsError, long Seals = 0);

/// <summary>Why something cannot be started at the moment.</summary>
/// <param name="Short">What to do about it, in as few words as fit on a button.</param>
internal sealed record Obstacle(string Short, string Detail);

/// <summary>One sortable area: the bags, or a section of the armoury chest.</summary>
internal sealed record OrganizeSection(string Name, int SlotCount, IReadOnlyList<PlacedItem> Items, Arrangement Arrangement)
{
    public const string InventoryName = "Inventory";

    public bool IsInventory => this.Name == InventoryName;

    public int Moved { get; } = Arrangement.MovedItems(Items);
}

/// <summary>Everything the user interface needs. Keeping it behind an interface allows rendering the UI without the game.</summary>
internal interface IApp
{
    Configuration Config { get; }

    /// <summary>False while no character is logged in.</summary>
    bool IsReady { get; }

    string WorldName { get; }

    float Scale { get; }

    bool PricesLoading { get; }

    string? PriceError { get; }

    IReadOnlyList<Verdict> Verdicts { get; }

    IReadOnlyList<PlannedListing> Listings { get; }

    IReadOnlyDictionary<uint, JobInfo> Jobs { get; }

    IReadOnlyList<OrganizeSection> Sections { get; }

    IReadOnlyList<HistoryEntry> History { get; }

    RunView? Run { get; }

    bool CanUndoOrganize { get; }

    /// <summary>Saves the configuration and re-evaluates everything.</summary>
    void ConfigChanged();

    void RefreshPrices();

    bool IsSelected(Verdict verdict);

    void SetSelected(IEnumerable<Verdict> verdicts, bool selected);

    void SetRule(uint itemId, bool hq, RuleAction? action);

    /// <summary>Why an action cannot be started at the moment, or null when it can.</summary>
    Obstacle? WhyNot(CleanupAction action);

    void Start(CleanupAction action);

    /// <summary>Why prices of existing listings cannot be updated at the moment, or null when they can.</summary>
    string? WhyNotUpdatePrices { get; }

    /// <summary>Adjusts everything the retainers already have for sale to the current market.</summary>
    void UpdatePrices();

    /// <summary>Why duplicates cannot be stored at the moment, or null when they can.</summary>
    string? WhyNotStore { get; }

    /// <summary>Moves items onto the stacks that the open saddlebag or the retainers already have of them.</summary>
    void StoreDuplicates();

    void StopRun();

    void DismissRun();

    void Organize(bool stowGear);

    void UndoOrganize();

    void ClearHistory();

    ItemDef? FindItem(uint itemId);

    IReadOnlyList<ItemDef> SearchItems(string text, int limit);

    /// <summary>Draws an item icon over the given screen area.</summary>
    void DrawIcon(uint iconId, bool hq, Vector2 min, Vector2 max, float alpha);

    IDisposable PushIconFont();
}
