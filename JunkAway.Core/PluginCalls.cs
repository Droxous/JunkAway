namespace JunkAway.Core;

/// <summary>Answers to another plugin that wants something sold. The numbers never change.</summary>
public enum SellAnswer
{
    Started = 0,
    NothingToSell = 1,

    /// <summary>A run is in progress, whoever started it.</summary>
    Busy = 2,

    /// <summary>Items or prices are still being read. Asking again a moment later helps.</summary>
    NotReady = 3,

    /// <summary>No shop is open, or the character can't sell now.</summary>
    NotPossible = 4,

    /// <summary>Practice mode is on, or the player wants to be asked before every sale.</summary>
    NeedsPlayer = 5,
}

/// <summary>What became of the last sale for another plugin. The numbers never change.</summary>
public enum SaleState
{
    None = 0,
    Running = 1,
    Done = 3,
    Failed = 4,
    Stopped = 5,
}

/// <summary>Decides what other plugins may start.</summary>
public static class PluginCalls
{
    /// <summary>What the player has to do comes first, as neither waiting nor walking to a vendor changes it.</summary>
    public static SellAnswer Decide(bool needsPlayer, bool isRunning, bool canSell, bool isReady, bool hasItems) =>
        needsPlayer ? SellAnswer.NeedsPlayer
        : isRunning ? SellAnswer.Busy
        : !canSell ? SellAnswer.NotPossible
        : !isReady ? SellAnswer.NotReady
        : hasItems ? SellAnswer.Started
        : SellAnswer.NothingToSell;

    /// <summary>Whether the prices are good enough to answer. Without the price service only what is sold for certain can be told.</summary>
    /// <param name="hasPrices">Every item in the bags that can be sold on the market has been looked up.</param>
    public static bool IsReady(bool hasPrices, bool hasError, bool hasItems) => hasPrices || hasError && hasItems;
}
