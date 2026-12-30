using JunkAway.Core;

namespace JunkAway.Services;

/// <param name="Gil">What it brought. For deliveries this counts company seals.</param>
public sealed record HistoryEntry(
    DateTime Time, CleanupAction Action, uint ItemId, string Name, uint IconId, bool IsHq, int Quantity, long Gil, bool Practice, int? OldPrice = null)
{
    /// <summary>True for changed prices, in which case <see cref="Gil"/> is the new unit price.</summary>
    public bool IsPriceChange => this.OldPrice is not null;
}

/// <summary>Remembers what has been sold, listed and discarded.</summary>
internal sealed class History
{
    private const int MaxEntries = 1000;

    private readonly JsonFile<List<HistoryEntry>> file;
    private readonly List<HistoryEntry> entries;

    public History(string path)
    {
        this.file = new JsonFile<List<HistoryEntry>>(path);
        this.entries = this.file.Load();
    }

    /// <summary>Newest last.</summary>
    public IReadOnlyList<HistoryEntry> Entries => this.entries;

    public void Add(HistoryEntry entry)
    {
        this.entries.Add(entry);
        if (this.entries.Count <= MaxEntries)
            return;

        // Rehearsals must not push out what really happened.
        this.entries.RemoveAt(Math.Max(0, this.entries.FindIndex(e => e.Practice)));
    }

    public void Clear()
    {
        this.entries.Clear();
        this.Save();
    }

    public void Save() => this.file.Save(this.entries);
}
