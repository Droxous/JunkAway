using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.Runners;

/// <summary>
/// Everything a summoning bell is good for, calling each retainer only once. The work itself is done by the runs that also exist on
/// their own.
/// </summary>
internal sealed class RoundRunner : RetainerRunner
{
    private readonly RepriceRunner? reprice;
    private readonly MarketRunner? market;
    private readonly VendorRunner? vendor;
    private readonly StorageRunner? storage;
    private readonly List<Runner> parts = [];

    private Runner? active;
    private bool hasSold;

    public RoundRunner(IRunnerHost host, RoundParts wanted, IReadOnlyList<Verdict> junk, IReadOnlyList<PlannedListing> listings, bool startStacks)
        : base(host, "Retainer round")
    {
        T Add<T>(T part)
            where T : Runner
        {
            this.parts.Add(part);
            return part;
        }

        if (wanted.UpdatePrices)
            this.reprice = Add(new RepriceRunner(host));
        if (wanted.List && listings.Count > 0)
            this.market = Add(new MarketRunner(host, listings));
        if (wanted.Sell && junk.Count > 0)
            this.vendor = Add(new VendorRunner(host, junk));

        // Storing always really happens, which has no place in a rehearsal.
        if (wanted.Store && !this.Practice)
            this.storage = Add(new StorageRunner(host, startStacks, onlyRetainers: true));
    }

    /// <summary>Only updating prices needs the retainers in practice mode.</summary>
    public override bool ActsInPractice => this.reprice is not null;

    public override string Status
    {
        get => this.active?.Status ?? base.Status;
        protected set => base.Status = value;
    }

    public override int Total => this.parts.Sum(p => p.Total);

    public override int Done => this.parts.Sum(p => p.Done);

    public override int Skipped => this.parts.Sum(p => p.Skipped);

    public override long Gil => this.parts.Sum(p => p.Gil);

    public override IReadOnlyList<string> Log => [.. base.Log, .. this.parts.SelectMany(p => p.Log.Prepend($"-- {p.Title}: {p.Done} done, {p.Skipped} skipped"))];

    public override string? Outcome =>
        this.parts.Where(p => p != this.storage).Select(p => p.Outcome).OfType<string>().ToList() is { Count: > 0 } outcomes ? string.Join(". ", outcomes) : null;

    protected override Station Main => throw new NotSupportedException();

    public override IEnumerable<float> Execute()
    {
        if (this.Practice)
        {
            foreach (var part in new Runner?[] { this.vendor, this.market }.OfType<Runner>())
            {
                foreach (var wait in this.Run(part, part.Execute()))
                    yield return wait;
            }

            if (this.reprice is null)
                yield break;
        }

        foreach (var wait in this.VisitAll())
            yield return wait;
    }

    public override IEnumerable<float> WorkOnOpenRetainer() => throw new NotSupportedException();

    public override void CleanUp()
    {
        foreach (var part in this.parts)
            part.CleanUp();
    }

    public override void Dispose()
    {
        base.Dispose();
        foreach (var part in this.parts)
            (part as IDisposable)?.Dispose();
    }

    protected override IEnumerable<Station> StationsFor(int listings)
    {
        var lists = !this.Practice && this.market?.CanUse(listings) == true;
        if ((this.reprice is not null && listings > 0) || lists)
            yield return Sales(() => this.WorkOnSales(listings > 0, lists));
        if (!this.Practice && (this.storage is not null || (this.vendor is not null && !this.hasSold)))
            yield return Storage(this.WorkOnStorage);
    }

    private IEnumerable<float> WorkOnSales(bool hasListings, bool lists)
    {
        // Old prices first, so that new listings do not get compared twice.
        if (this.reprice is not null && hasListings)
        {
            foreach (var wait in this.Run(this.reprice, this.reprice.WorkOnOpenRetainer()))
                yield return wait;
        }

        if (this.market is not null && lists)
        {
            foreach (var wait in this.Run(this.market, this.market.WorkOnOpenRetainer()))
                yield return wait;
        }
    }

    private IEnumerable<float> WorkOnStorage()
    {
        // Selling makes room, and one retainer can take all of it.
        if (this.vendor is not null && !this.hasSold)
        {
            this.hasSold = true;
            foreach (var wait in this.Run(this.vendor, this.vendor.Execute()))
                yield return wait;
        }

        if (this.storage is not null)
        {
            foreach (var wait in this.Run(this.storage, this.storage.WorkOnOpenRetainer()))
                yield return wait;
        }
    }

    private IEnumerable<float> Run(Runner part, IEnumerable<float> work)
    {
        this.active = part;
        foreach (var wait in work)
            yield return wait;
        this.active = null;
    }
}
