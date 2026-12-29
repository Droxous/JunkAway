using Dalamud.Configuration;
using JunkAway.Core;

namespace JunkAway;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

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

    /// <summary>Pause between two actions, in milliseconds. A little random variation is added on top.</summary>
    public int ActionDelay { get; set; } = 350;

    public const int MinimumActionDelay = 150;
}
