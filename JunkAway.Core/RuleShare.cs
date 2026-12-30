using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace JunkAway.Core;

/// <summary>Turns rules into a short text that can be sent to somebody else, and back. Imported text is never trusted.</summary>
public static class RuleShare
{
    private const string Prefix = "JunkAway1:";
    private const int MaxTextLength = 1_000_000;
    private const int MaxJsonLength = 4_000_000;
    private const int MaxEntries = 20_000;
    private const int MaxGroups = 200;
    private const int MaxNameLength = 64;

    private sealed record Payload(Dictionary<uint, int[]>? Rules, Dictionary<uint, int>? Keep, List<GroupRule>? Groups = null);

    public static string Export(ItemRules rules)
    {
        var payload = new Payload(
            rules.Entries.ToDictionary(e => e.Key, e => new[] { (int)e.Value.Action, e.Value.MinUnitPrice }),
            rules.KeepAtLeast,
            rules.Groups);
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize))
            JsonSerializer.Serialize(gzip, payload);
        return Prefix + Convert.ToBase64String(output.ToArray());
    }

    /// <summary>Reads shared rules. Entries that make no sense, or for items the game does not have, are left out.</summary>
    /// <returns>Null when the text does not contain any usable rules.</returns>
    public static ItemRules? Import(string? text, Func<uint, bool> itemExists)
    {
        text = text?.Trim();
        if (text is null || text.Length > MaxTextLength || !text.StartsWith(Prefix, StringComparison.Ordinal))
            return null;

        Payload? payload;
        try
        {
            using var gzip = new GZipStream(new MemoryStream(Convert.FromBase64String(text[Prefix.Length..])), CompressionMode.Decompress);
            var json = new byte[MaxJsonLength + 1];
            var length = gzip.ReadAtLeast(json, json.Length, throwOnEndOfStream: false);
            if (length > MaxJsonLength)
                return null;
            payload = JsonSerializer.Deserialize<Payload>(Encoding.UTF8.GetString(json, 0, length));
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or JsonException)
        {
            return null;
        }

        var result = new ItemRules();
        foreach (var (key, values) in (payload?.Rules ?? []).Take(MaxEntries))
        {
            var (itemId, hq) = ItemRules.Split(key);
            if (values is not { Length: 2 } || !Enum.IsDefined((RuleAction)values[0]) || !itemExists(itemId) || result.IsLocked(itemId))
                continue;

            result.Set(itemId, hq, (RuleAction)values[0]);
            if (result.Entries.TryGetValue(key, out var rule))
                rule.MinUnitPrice = Math.Clamp(values[1], 0, PriceAdvisor.MaxUnitPrice);
        }

        foreach (var (itemId, amount) in (payload?.Keep ?? []).Take(MaxEntries))
        {
            if (itemExists(itemId))
                result.SetAmountToKeep(itemId, amount);
        }

        foreach (var group in (payload?.Groups ?? []).Take(MaxGroups))
        {
            if (group is null || !Enum.IsDefined(group.Action) || (group.Kind is { } kind && !Enum.IsDefined(kind)) || group.Name is null)
                continue;

            group.Name = group.Name.Length > MaxNameLength ? group.Name[..MaxNameLength] : group.Name;
            group.Rarity = Math.Clamp(group.Rarity, 0, 4);
            group.MinItemLevel = Math.Clamp(group.MinItemLevel, 0, GroupRule.HighestItemLevel);
            group.MaxItemLevel = Math.Clamp(group.MaxItemLevel, 0, GroupRule.HighestItemLevel);
            if (group.HasConditions)
                result.Groups.Add(group);
        }

        return result.Entries.Count + result.KeepAtLeast.Count + result.Groups.Count > 0 ? result : null;
    }

    /// <summary>How many of the player's own decisions would change by merging.</summary>
    public static int CountConflicts(ItemRules mine, ItemRules theirs) =>
        theirs.Entries.Count(e => !mine.IsLocked(ItemRules.Split(e.Key).ItemId) && mine.Entries.TryGetValue(e.Key, out var own) && own.Action != e.Value.Action)
        + theirs.KeepAtLeast.Count(e => mine.AmountToKeep(e.Key) is > 0 and var own && own < e.Value);

    /// <summary>Adds shared rules. The player's own locks always stay, and of two amounts to keep the larger one wins.</summary>
    public static void Merge(ItemRules mine, ItemRules theirs)
    {
        foreach (var (key, rule) in theirs.Entries)
        {
            var (itemId, hq) = ItemRules.Split(key);
            if (mine.IsLocked(itemId))
                continue;

            mine.Set(itemId, hq, rule.Action);
            if (rule.Action != RuleAction.Lock)
                mine.Entries[key].MinUnitPrice = rule.MinUnitPrice;
        }

        foreach (var (itemId, amount) in theirs.KeepAtLeast)
            mine.SetAmountToKeep(itemId, Math.Max(amount, mine.AmountToKeep(itemId)));

        // At the end, so that the player's own groups still decide first.
        mine.Groups.AddRange(theirs.Groups.Where(g => !mine.Groups.Exists(g.IsSameAs)).ToList());
    }
}
