using System.IO;
using System.Text.Json;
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

    private readonly string path;
    private readonly List<HistoryEntry> entries = [];

    public History(string path)
    {
        this.path = path;
        try
        {
            if (File.Exists(path))
                this.entries = JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Svc.Log.Warning(ex, "Could not read the history, starting a new one");
        }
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

    public void Save()
    {
        try
        {
            // In two steps, so that a crash in between cannot leave half a file behind.
            var temporary = this.path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(this.entries));
            File.Move(temporary, this.path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Svc.Log.Warning(ex, "Could not save the history");
        }
    }
}
