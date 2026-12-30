namespace JunkAway.Core;

/// <summary>What came out of one kind of item so far.</summary>
public sealed class DesynthYield
{
    public int Runs { get; set; }

    public int ItemLevel { get; set; }

    public uint JobId { get; set; }

    /// <summary>Total amount by material.</summary>
    public Dictionary<uint, long> Materials { get; set; } = [];
}

/// <summary>
/// Learns from the player's own results what desynthesis brings, as the game does not reveal its chances anywhere.
/// </summary>
public sealed class DesynthYields
{
    /// <summary>Results vary a lot, so a single lucky one must not decide anything.</summary>
    public const int RunsNeeded = 3;

    /// <summary>Similar gear is a weaker hint, which takes more results.</summary>
    public const int SimilarRunsNeeded = 6;

    public Dictionary<uint, DesynthYield> Items { get; set; } = [];

    /// <summary>Everything that ever came out, as those are the items whose prices matter.</summary>
    public IEnumerable<uint> Materials => this.Items.Values.SelectMany(y => y.Materials.Keys).Distinct();

    public void Record(ItemDef source, IEnumerable<(uint ItemId, int Quantity)> results)
    {
        if (!this.Items.TryGetValue(source.Id, out var yield))
            this.Items[source.Id] = yield = new DesynthYield();

        yield.Runs++;
        yield.ItemLevel = source.ItemLevel;
        yield.JobId = source.DesynthJobId;
        foreach (var (key, quantity) in results)
        {
            var itemId = ItemRules.Split(key).ItemId;
            if (itemId != 0 && quantity > 0)
                yield.Materials[itemId] = yield.Materials.GetValueOrDefault(itemId) + quantity;
        }
    }

    /// <summary>Average worth of one desynthesis, or null while too little is known.</summary>
    /// <param name="valueOf">Worth of one unit of a material, or null when that is unknown.</param>
    public double? Estimate(ItemDef def, Func<uint, double?> valueOf)
    {
        if (this.Items.GetValueOrDefault(def.Id) is { Runs: >= RunsNeeded } own)
            return Average([own], valueOf);

        var similar = this.Items.Values.Where(y => y.JobId == def.DesynthJobId && y.ItemLevel == def.ItemLevel).ToList();
        return similar.Sum(y => y.Runs) >= SimilarRunsNeeded ? Average(similar, valueOf) : null;
    }

    private static double? Average(List<DesynthYield> yields, Func<uint, double?> valueOf)
    {
        double total = 0;
        foreach (var (itemId, quantity) in yields.SelectMany(y => y.Materials))
        {
            if (valueOf(itemId) is not { } value)
                return null;
            total += value * quantity;
        }

        return total / yields.Sum(y => y.Runs);
    }
}
