using Dalamud.Configuration;
using JunkAway.Core;

namespace JunkAway;

/// <summary>What to do at a summoning bell, all in one go.</summary>
public sealed class RoundParts
{
    public bool UpdatePrices { get; set; } = true;

    public bool List { get; set; } = true;

    public bool Sell { get; set; } = true;

    public bool Store { get; set; } = true;

    public bool IsEmpty => this is { UpdatePrices: false, List: false, Sell: false, Store: false };
}

/// <summary>How the last run of a kind went.</summary>
/// <param name="Problem">Null when it worked.</param>
public sealed record ActionCheck(DateTime Time, string Version, string? Problem);

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public const int CurrentVersion = 2;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>While on, runs only report what they would do.</summary>
    public bool PracticeMode { get; set; } = true;

    public CleanupSettings Cleanup { get; set; } = new();

    public OrganizeSettings Organize { get; set; } = new();

    /// <summary>Ask the market board for current listings before putting anything up for sale.</summary>
    public bool VerifyLivePrices { get; set; } = true;

    public bool ConfirmRuns { get; set; } = true;

    public bool ShowOverlay { get; set; } = true;

    public bool SellWhenVendorOpens { get; set; }

    public bool OrganizeAfterCleanup { get; set; }

    public bool OrganizeOnZoneChange { get; set; }

    public bool MergeStacksBeforeOrganizing { get; set; } = true;

    /// <summary>When storing duplicates, continue in a free slot once the existing stacks are full.</summary>
    public bool StoreStartsNewStacks { get; set; }

    /// <summary>What a retainer round consists of.</summary>
    public RoundParts Round { get; set; } = new();

    /// <summary>Whether each kind of run has worked in the game so far.</summary>
    public Dictionary<CleanupAction, ActionCheck> Checks { get; set; } = [];

    /// <summary>Pause between two actions, in milliseconds. A little random variation is added on top.</summary>
    public int ActionDelay { get; set; } = 350;

    public const int MinimumActionDelay = 150;

    /// <summary>Practice is harmless. What cannot be bought back always deserves a second look.</summary>
    public bool AsksBefore(CleanupAction action) =>
        !this.PracticeMode && action != CleanupAction.Extract && (this.ConfirmRuns || action is not (CleanupAction.Vendor or CleanupAction.Market));

    /// <summary>Brings settings that an older version saved up to date. Returns false when there was nothing to do.</summary>
    public bool Upgrade()
    {
        if (this.Version >= CurrentVersion)
            return false;

        this.Cleanup.EnableDeliveries();
        this.Version = CurrentVersion;
        return true;
    }
}
