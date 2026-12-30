namespace JunkAway.Core;

/// <summary>What a piece of gear is good for. Every piece raises something else, but only these decide who should wear it.</summary>
[Flags]
public enum MainStats
{
    None = 0,
    Strength = 1,
    Dexterity = 2,
    Intelligence = 4,
    Mind = 8,
    Crafting = 16,
    Gathering = 32,
}

/// <param name="IsWearable">False when the job still has to gain some levels.</param>
/// <param name="HasSet">False when there is no gear set for the job, so that this may be all it has.</param>
public sealed record GearNeed(JobInfo Job, bool IsWearable, bool HasSet);

/// <summary>
/// Tells the few pieces of gear that a job would really put on from all those that are merely better than what it wears. Looks at
/// everything the player has at once, as five better helmets are four too many.
/// </summary>
public sealed class GearNeeds
{
    private sealed record Candidate(JobInfo Job, bool HasSet, int LevelNow);

    private readonly IReadOnlyList<ItemStack> gear;
    private readonly IReadOnlyDictionary<uint, JobInfo> jobs;
    private readonly IReadOnlyList<GearsetInfo> gearsets;
    private readonly Dictionary<GearSlot, List<Candidate>> candidates = [];
    private readonly Dictionary<(uint Job, GearSlot Slot), List<ItemStack>> wearers = [];

    /// <param name="owned">Everything in bags, armoury chest and on the character.</param>
    /// <param name="isLeaving">True for what the player wants to get rid of, which nobody should count on.</param>
    public GearNeeds(IEnumerable<ItemStack> owned, IReadOnlyDictionary<uint, JobInfo> jobs, IReadOnlyList<GearsetInfo> gearsets, Func<ItemStack, bool> isLeaving)
    {
        this.gear = owned.Where(s => s.Def.IsGear && (s.Gearsets.Count > 0 || !isLeaving(s))).ToList();
        this.jobs = jobs;
        this.gearsets = gearsets;
    }

    /// <summary>The job that needs a piece, or null when every job has something better or cannot use it any time soon.</summary>
    /// <param name="levelsAhead">How many levels a job may still be missing.</param>
    /// <param name="counts">Whether a need is reason enough to keep the piece. Every job gets asked, not just the first.</param>
    public GearNeed? Find(ItemStack stack, int levelsAhead, Func<GearNeed, bool> counts)
    {
        var def = stack.Def;
        if (def.Slot is not { } slot)
            return null;

        GearNeed? later = null;
        foreach (var (job, hasSet, levelNow) in this.CandidatesFor(slot))
        {
            if (def.ItemLevel <= levelNow || def.EquipLevel > job.Level + levelsAhead || !def.Suits(job)
                || (!hasSet && slot != GearSlot.MainHand && def.CanBeEarnedAgain && def.EquipLevel <= job.Level - GearUse.RecentLevels))
                continue;

            // For now, only what can be worn now competes. For later, what can be worn now is just as good if it is better.
            var isWearable = def.EquipLevel <= job.Level;
            var limit = isWearable ? job.Level : job.Level + levelsAhead;
            var better = this.WearableBy(job, slot).Count(o => o.Def.EquipLevel <= limit && !IsSamePlace(o, stack) && IsBetter(o, stack));
            if (better >= (slot == GearSlot.Ring ? 2 : 1))
                continue;

            var need = new GearNeed(job, isWearable, hasSet);
            if (!counts(need))
                continue;
            if (isWearable)
                return need;
            later ??= need;
        }

        return later;
    }

    /// <summary>With only one ring in a gear set, there is room for another.</summary>
    private static bool HasRoom(GearsetInfo gearset, GearSlot slot) => slot == GearSlot.Ring && gearset.Items.Count(i => i.Slot == slot) == 1;

    private static bool IsSamePlace(ItemStack a, ItemStack b) => a.Area == b.Area && a.Container == b.Container && a.Slot == b.Slot;

    private static bool IsBetter(ItemStack a, ItemStack b) => Rank(a).CompareTo(Rank(b)) > 0;

    /// <summary>A strict order, so that of two equal pieces exactly one stays. Preferably one that stays anyway.</summary>
    private static (int, bool, bool, int, uint, uint, int) Rank(ItemStack s) =>
        (s.Def.ItemLevel, s.IsHq, s.Gearsets.Count > 0 || s.Area == BagArea.Equipped, s.MateriaCount, s.Def.Id, uint.MaxValue - s.Container, -s.Slot);

    private List<ItemStack> WearableBy(JobInfo job, GearSlot slot)
    {
        if (!this.wearers.TryGetValue((job.Id, slot), out var result))
            this.wearers[(job.Id, slot)] = result = this.gear.Where(s => s.Def.Slot == slot && s.Def.Suits(job)).ToList();
        return result;
    }

    private List<Candidate> CandidatesFor(GearSlot slot)
    {
        if (this.candidates.TryGetValue(slot, out var result))
            return result;

        this.candidates[slot] = result = [];
        foreach (var job in this.jobs.Values.Where(j => j.Level > 0))
        {
            var sets = this.gearsets.Where(g => g.JobId == job.Id).ToList();
            if (sets.Count == 0)
            {
                // Whatever a class can wear, the job it turns into can wear as well.
                if (!this.jobs.Values.Any(j => j.Id != job.Id && j.BaseClass == job.Id))
                    result.Add(new Candidate(job, false, 0));
                continue;
            }

            // An empty off-hand usually means that the main hand occupies both.
            if (slot == GearSlot.OffHand && !sets.Exists(g => g.SlotItemLevels.ContainsKey(slot)))
                continue;
            result.Add(new Candidate(job, true, sets.Max(g => HasRoom(g, slot) ? 0 : g.SlotItemLevels.GetValueOrDefault(slot))));
        }

        return result;
    }
}
