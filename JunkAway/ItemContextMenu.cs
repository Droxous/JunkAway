using Dalamud.Game.Gui.ContextMenu;
using JunkAway.Core;
using JunkAway.UI;

namespace JunkAway;

/// <summary>Adds locking and rules to the right-click menu of inventory items.</summary>
internal sealed class ItemContextMenu : IDisposable
{
    private readonly App app;

    public ItemContextMenu(App app)
    {
        this.app = app;
        Svc.ContextMenu.OnMenuOpened += this.OnMenuOpened;
    }

    public void Dispose() => Svc.ContextMenu.OnMenuOpened -= this.OnMenuOpened;

    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (args.Target is not MenuTargetInventory { TargetItem: { } item } || item.BaseItemId == 0)
            return;

        var itemId = item.BaseItemId;
        var hq = item.IsHq;
        var current = this.app.Config.Cleanup.Rules.Find(itemId, hq)?.Action;
        args.AddMenuItem(new MenuItem
        {
            Name = current is null ? "JunkAway" : $"JunkAway: {RuleMenu.Label(current)}",
            PrefixChar = 'J',
            IsSubmenu = true,
            OnClicked = clicked => clicked.OpenSubmenu("JunkAway", this.CreateEntries(itemId, hq, current)),
        });
    }

    private List<MenuItem> CreateEntries(uint itemId, bool hq, RuleAction? current)
    {
        var entries = new List<MenuItem>();
        foreach (var option in new RuleAction?[] { RuleAction.Lock, RuleAction.Vendor, RuleAction.Market, RuleAction.Discard, null })
        {
            entries.Add(new MenuItem
            {
                Name = option == RuleAction.Lock ? "Lock" : RuleMenu.Label(option),
                IsEnabled = option != current,
                OnClicked = _ => this.app.SetRule(itemId, hq, option),
            });
        }

        return entries;
    }
}
