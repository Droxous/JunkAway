using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using JunkAway.Core;
using JunkAway.Services;
using JunkAway.UI;

namespace JunkAway;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/junkaway";
    private const string ShortCommand = "/ja";

    internal static readonly (string Command, string Description)[] CommandHelp =
    [
        (Command, "Open or close JunkAway"),
        ($"{Command} sell", "Sell to the open vendor"),
        ($"{Command} list", "List on the market through the open retainer window"),
        ($"{Command} reprice", "Update the prices of what your retainers have for sale"),
        ($"{Command} deliver", "Hand in gear for seals through the open expert delivery list"),
        ($"{Command} desynth", "Desynthesize gear"),
        ($"{Command} extract", "Extract materia from fully spiritbound gear"),
        ($"{Command} store", "Move duplicates to the open saddlebag or your retainers"),
        ($"{Command} fetch", "Bring junk from the open saddlebag or your retainers to your bags"),
        ($"{Command} round", "Visit all retainers: update prices, list, sell and store"),
        ($"{Command} organize", "Organize bags and armoury chest"),
        ($"{Command} stop", "Stop whatever is running"),
        ($"{Command} settings", "Open the settings"),
    ];

    private readonly WindowSystem windows = new("JunkAway");
    private readonly App app;
    private readonly Endpoints endpoints;
    private readonly ItemContextMenu contextMenu;
    private readonly MainWindow main;

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        pluginInterface.Create<Svc>();
        this.app = new App();
        this.endpoints = new Endpoints(this.app);
        this.contextMenu = new ItemContextMenu(this.app);
        this.main = new MainWindow(this.app);
        this.windows.AddWindow(this.main);
        this.windows.AddWindow(new OverlayWindow(this.app, () => this.main.Open(Page.CleanUp), this.main.BeginRound));

        Svc.Commands.AddHandler(Command, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "Open or close JunkAway.\n" + string.Join("\n", CommandHelp.Skip(1).Select(c => $"{c.Command} → {c.Description}")),
        });

        // The short form is a convenience only, another plugin may own it already.
        if (!Svc.Commands.Commands.ContainsKey(ShortCommand))
            Svc.Commands.AddHandler(ShortCommand, new CommandInfo(this.OnCommand) { HelpMessage = $"Short for {Command}." });
        else
            this.shortCommandTaken = true;

        pluginInterface.UiBuilder.Draw += this.Draw;
        pluginInterface.UiBuilder.OpenMainUi += this.OpenMain;
        pluginInterface.UiBuilder.OpenConfigUi += this.OpenSettings;
    }

    private readonly bool shortCommandTaken;

    public void Dispose()
    {
        Svc.PluginInterface.UiBuilder.Draw -= this.Draw;
        Svc.PluginInterface.UiBuilder.OpenMainUi -= this.OpenMain;
        Svc.PluginInterface.UiBuilder.OpenConfigUi -= this.OpenSettings;
        Svc.Commands.RemoveHandler(Command);
        if (!this.shortCommandTaken)
            Svc.Commands.RemoveHandler(ShortCommand);
        this.windows.RemoveAllWindows();
        this.contextMenu.Dispose();
        this.endpoints.Dispose();
        this.app.Dispose();
    }

    private void Draw()
    {
        this.app.IsWatched = this.main.IsOpen || OverlayWindow.IsAnchorOpen;
        this.windows.Draw();
    }

    private void OpenMain() => this.main.Open(Page.CleanUp);

    private void OpenSettings() => this.main.Open(Page.Settings);

    private void OnCommand(string command, string arguments)
    {
        switch (arguments.Trim().ToLowerInvariant())
        {
            case "":
                this.main.Toggle();
                break;
            case "sell":
                this.StartFromCommand(CleanupAction.Vendor);
                break;
            case "list":
                this.StartFromCommand(CleanupAction.Market);
                break;
            case "reprice":
                if (this.app.WhyNotUpdatePrices is { } obstacle)
                    Svc.Chat.PrintError(obstacle, "JunkAway");
                else
                    this.app.UpdatePrices();
                break;
            case "deliver":
                this.StartFromCommand(CleanupAction.Deliver);
                break;
            case "desynth":
                this.StartFromCommand(CleanupAction.Desynth);
                break;
            case "extract":
                this.StartFromCommand(CleanupAction.Extract);
                break;
            case "fetch":
                if (this.app.WhyNotFetch is { } blocker)
                    Svc.Chat.PrintError(blocker.Detail, "JunkAway");
                else
                    this.app.FetchJunk();
                break;
            case "round":
                this.app.Refresh();
                if (this.app.WhyNotRound is { } reason)
                    Svc.Chat.PrintError(reason.Detail, "JunkAway");
                else if (this.app.PricesLoading && this.app.Config.Round is { List: true } or { Sell: true })
                    Svc.Chat.Print("Prices are still loading, please try again in a moment", "JunkAway");
                else
                    this.main.BeginRound();
                break;
            case "store":
                if (this.app.WhyNotStore is { } problem)
                    Svc.Chat.PrintError(problem, "JunkAway");
                else
                    this.app.StoreDuplicates();
                break;
            case "organize":
                this.app.Organize(stowGear: false);
                break;
            case "stop":
                this.app.StopRun();
                break;
            case "settings":
                this.OpenSettings();
                break;
            default:
                Svc.Chat.PrintError($"Unknown option. Try {string.Join(", ", CommandHelp.Select(c => c.Command))}", "JunkAway");
                break;
        }
    }

    private void StartFromCommand(CleanupAction action)
    {
        if (this.app.WhyNot(action) is { } obstacle)
        {
            Svc.Chat.PrintError(obstacle.Detail, "JunkAway");
            return;
        }

        this.app.Refresh();
        var hasWork = action switch
        {
            CleanupAction.Market => this.app.Listings.Count > 0,
            CleanupAction.Extract => this.app.Extractable.Count > 0,
            _ => this.app.Verdicts.Any(v => v.Action == action && this.app.IsSelected(v)),
        };
        if (hasWork)
            this.main.Begin(action);
        else
            Svc.Chat.Print(this.app.PricesLoading ? "Prices are still loading, please try again in a moment" : "Nothing to do", "JunkAway");
    }
}
