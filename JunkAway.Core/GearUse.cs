namespace JunkAway.Core;

/// <summary>Tells whether any job of the player still gains something from a piece of gear.</summary>
public static class GearUse
{
    /// <summary>Blue. Anything rarer, such as relics, only goes when the player makes a rule for it.</summary>
    public const int HighestRarity = 3;

    /// <summary>Without a gear set, only gear from around the level of a job looks like something that it wears.</summary>
    internal const int RecentLevels = 10;

    /// <summary>
    /// True when every job that can wear a piece, now or later, already has something at least as good. When in doubt it is false, and that
    /// includes gear for level 1: glamour, event rewards and earrings with a bonus all look worthless by their item level.
    /// </summary>
    public static bool IsOutgrown(ItemDef def, AdvisorContext context) =>
        def is { IsGear: true, EquipLevel: > 1, JobMask: not 0 }
        && context.Gearsets.Count > 0
        && context.Jobs.Values.Any(j => j.Level > 0)
        && FindUse(def, context, _ => true) is null;

    /// <summary>Finds a job that can wear a piece right now and has nothing as good.</summary>
    public static JobInfo? FindUpgrade(ItemDef def, AdvisorContext context) => FindUse(def, context, job => def.EquipLevel <= job.Level);

    /// <summary>Finds a job that is still leveling, can wear a piece soon and has nothing as good.</summary>
    public static JobInfo? FindGrowth(ItemDef def, AdvisorContext context, int levels) =>
        FindUse(def, context, job => def.EquipLevel > job.Level && def.EquipLevel <= job.Level + levels);

    /// <summary>
    /// Finds a job that nobody made a gear set for yet and that has nothing as good. Gear from far below its level doesn't count, or the bags
    /// would fill up with it. Weapons and tools do count, as without one the job could not be used at all.
    /// </summary>
    public static JobInfo? FindWithoutGearset(ItemDef def, AdvisorContext context, Func<JobInfo, bool> hasLevel) =>
        FindUse(def, context, job => (def.Slot == GearSlot.MainHand || def.EquipLevel > job.Level - RecentLevels) && hasLevel(job) && context.Gearsets.All(g => g.JobId != job.Id));

    private static JobInfo? FindUse(ItemDef def, AdvisorContext context, Func<JobInfo, bool> hasLevel) => def.Slot is not { } slot
        ? null
        : context.Jobs.Values
            .Where(j => j.Level > 0 && (def.JobMask & j.Mask) != 0 && hasLevel(j) && !IsReplaced(j, context))
            .OrderBy(j => j.Priority)
            .FirstOrDefault(j => BestLevel(j, slot, context) is not { } best || def.ItemLevel > best);

    /// <summary>Nobody goes back to being a gladiator while there is a gear set for the paladin.</summary>
    private static bool IsReplaced(JobInfo job, AdvisorContext context) =>
        job.BaseClass == job.Id
        && context.Gearsets.All(g => g.JobId != job.Id)
        && context.Gearsets.Any(g => context.Jobs.TryGetValue(g.JobId, out var other) && other.BaseClass == job.Id);

    private static JobRole CraftOf(JobInfo job) => job.Role is JobRole.Crafter or JobRole.Gatherer ? job.Role : JobRole.None;

    /// <summary>Item level of the best a job has for a slot, or null when it has nothing.</summary>
    private static int? BestLevel(JobInfo job, GearSlot slot, AdvisorContext context)
    {
        var own = context.Gearsets.Where(g => g.JobId == job.Id).ToList();
        if (own.Count > 0)
        {
            // With only one ring in a gear set, there is room for another.
            var levels = own
                .Where(g => g.SlotItemLevels.ContainsKey(slot) && (slot != GearSlot.Ring || g.Items.Count(i => i.Slot == slot) != 1))
                .Select(g => g.SlotItemLevels[slot])
                .ToList();
            if (levels.Count > 0)
                return levels.Max();

            // An empty off-hand usually means the main hand occupies both.
            return slot == GearSlot.OffHand && own.Any(g => g.SlotItemLevels.ContainsKey(GearSlot.MainHand)) ? int.MaxValue : null;
        }

        // Without a gear set of its own, a job can still put on what another one wears. Rings only count in pairs. What fits everyone
        // still only helps some: a gatherer's ring does nothing in a fight.
        var needed = slot == GearSlot.Ring ? 2 : 1;
        var best = context.Gearsets
            .Where(g => context.Jobs.TryGetValue(g.JobId, out var other) && CraftOf(other) == CraftOf(job))
            .Select(g => g.Items.Where(i => i.Slot == slot && (i.JobMask & job.Mask) != 0 && i.EquipLevel <= job.Level).Select(i => i.ItemLevel).ToList())
            .Where(levels => levels.Count >= needed)
            .Select(levels => levels.Min())
            .ToList();
        return best.Count > 0 ? best.Max() : null;
    }
}
