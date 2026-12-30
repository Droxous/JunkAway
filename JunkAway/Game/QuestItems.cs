using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace JunkAway.Game;

/// <summary>What the quests in the journal ask for, such as the gear that a class quest wants to see. Framework thread only.</summary>
internal sealed unsafe class QuestItems
{
    /// <summary>The game counts quests from here.</summary>
    private const uint FirstQuest = 65536;

    /// <summary>Lower ids are gil, crystals and similar, and higher ones are kept in the pouch for key items.</summary>
    private const uint FirstItem = 100;

    private readonly Dictionary<uint, uint[]> known = [];

    public IReadOnlySet<uint> Read()
    {
        var items = new HashSet<uint>();
        var manager = QuestManager.Instance();
        if (manager == null)
            return items;

        foreach (var quest in manager->NormalQuests)
        {
            if (quest.QuestId != 0)
                items.UnionWith(this.ItemsOf(FirstQuest + quest.QuestId));
        }

        return items;
    }

    /// <summary>The script of a quest names them all, but not which of them are only shown. Keeping one too many does no harm.</summary>
    private uint[] ItemsOf(uint quest)
    {
        if (this.known.TryGetValue(quest, out var items))
            return items;

        return this.known[quest] = Svc.Data.GetExcelSheet<Quest>().GetRowOrDefault(quest) is not { } row ? [] : row.QuestParams
            .Where(p => p.ScriptArg >= FirstItem && p.ScriptInstruction.ExtractText().Contains("ITEM", StringComparison.Ordinal))
            .Select(p => p.ScriptArg)
            .Where(id => Svc.Data.GetExcelSheet<Item>().HasRow(id))
            .Distinct()
            .ToArray();
    }
}
