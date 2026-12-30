using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using JunkAway.Core;

namespace JunkAway.UI;

internal sealed class SettingsPage(IApp app, Widgets ui, TestTab test)
{
    private static readonly ItemKind[] ConfigurableKinds = Enum.GetValues<ItemKind>()
        .Except([ItemKind.SoulCrystal, ItemKind.Crystal, ItemKind.Currency])
        .ToArray();

    private Configuration Config => app.Config;

    private CleanupSettings Cleanup => app.Config.Cleanup;

    public void Draw()
    {
        using var tabs = ImRaii.TabBar("settings");
        if (!tabs)
            return;

        this.DrawTab("Protection", this.DrawProtection);
        this.DrawTab("What to sell", this.DrawPolicies);
        this.DrawTab("Market prices", this.DrawMarket);
        this.DrawTab("Behavior", this.DrawBehavior);
        this.DrawTab("Test", test.Draw);
    }

    private void DrawTab(string name, Action draw)
    {
        using var tab = ImRaii.TabItem(name);
        if (!tab)
            return;

        using var content = ImRaii.Child(name, Vector2.Zero);
        if (content)
            draw();
    }

    private void Toggle(string label, bool value, Action<bool> set, string? help = null) =>
        ui.Toggle(label, value, changed =>
        {
            set(changed);
            app.ConfigChanged();
        }, help);

    private void Number(string label, int value, int min, int max, Action<int> set, string unit = "", string? help = null, int step = 1) =>
        ui.Number(label, value, min, max, changed =>
        {
            set(changed);
            app.ConfigChanged();
        }, unit, help, step);

    private void DrawProtection()
    {
        ui.SectionTitle("Always protected", "Equipped gear, gear set items, soul crystals, crystals, currency and everything you have locked. No rule can override this.");
        this.Toggle(
            "Protect both qualities of gear set items",
            this.Cleanup.ProtectGearsetAnyQuality,
            v => this.Cleanup.ProtectGearsetAnyQuality = v,
            "When off, a normal quality copy may be sold while the high quality one is in a gear set.");

        ui.SectionTitle("Kept unless you make a rule", "These stop automatic decisions. An explicit rule for an item still wins.");
        this.Toggle("Gear that is an upgrade for one of your gear sets", this.Cleanup.KeepUpgrades, v => this.Cleanup.KeepUpgrades = v);
        this.Toggle("Items that a quest in your journal asks for", this.Cleanup.KeepQuestItems, v => this.Cleanup.KeepQuestItems = v);
        this.Toggle("Gear with materia attached", this.Cleanup.KeepMelded, v => this.Cleanup.KeepMelded = v);
        this.Toggle("Fully spiritbound gear", this.Cleanup.KeepSpiritbound, v => this.Cleanup.KeepSpiritbound = v, "Extract the materia before you sell it.");
        this.Toggle("Glamoured, dyed or crested gear", this.Cleanup.KeepPersonalized, v => this.Cleanup.KeepPersonalized = v);
        this.Toggle("Minions, mounts, rolls and cards you have not learned", this.Cleanup.KeepUnlearned, v => this.Cleanup.KeepUnlearned = v);
        this.Toggle("Items that fit into the armoire", this.Cleanup.KeepArmoire, v => this.Cleanup.KeepArmoire = v);
        this.Toggle("Unique and untradable items", this.Cleanup.KeepUniqueUntradable, v => this.Cleanup.KeepUniqueUntradable = v);
        this.Toggle("Tokens that exchange vendors accept", this.Cleanup.KeepExchangeCurrency, v => this.Cleanup.KeepExchangeCurrency = v);
        this.Toggle("Collectables", this.Cleanup.KeepCollectables, v => this.Cleanup.KeepCollectables = v);

        ImGui.Dummy(ui.S(0, 2));
        ImGui.AlignTextToFramePadding();
        ImGui.Text("Items of this rarity or better");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(160 * app.Scale);
        (int Rarity, string Name)[] rarities = [(2, "Green"), (3, "Blue"), (4, "Relic"), (0, "Do not check")];
        using (var combo = ImRaii.Combo("##rarity", rarities.FirstOrDefault(r => r.Rarity == this.Cleanup.KeepRarity, rarities[1]).Name))
        {
            if (combo)
            {
                foreach (var (rarity, name) in rarities)
                {
                    if (!ImGui.Selectable(name, rarity == this.Cleanup.KeepRarity))
                        continue;
                    this.Cleanup.KeepRarity = rarity;
                    app.ConfigChanged();
                }
            }
        }

        this.Number("item levels below your best gear set are kept", this.Cleanup.KeepItemLevelMargin, 0, 1000, v => this.Cleanup.KeepItemLevelMargin = v, help: "Below item level 500 it is less in proportion, so 50 means 10 at item level 100. Set to 0 to ignore item level.", step: 5);
        this.Number(
            "levels ahead: keep better gear that your jobs can wear soon",
            this.Cleanup.LevelingRange,
            0,
            100,
            v => this.Cleanup.LevelingRange = v,
            help: "Only for jobs with a gear set, and only if the gear is better than what is in there. Set to 0 to switch it off.");

        ui.SectionTitle(
            "Spare gear",
            "While you level, almost everything is better than what some job wears. Keeping all of it fills the armoury chest.");
        this.Toggle(
            "Let go of spare gear that is easy to get again",
            this.Cleanup.ReleaseSpareGear,
            v => this.Cleanup.ReleaseSpareGear = v,
            "Below the level cap, only the best piece per job and slot stays, and two rings. Covers crafted gear and what dungeons, quests and your Grand Company hand out. Gear sets, relics, job armor, materia, glamours and locks stay safe. Selling when a vendor opens leaves spare gear alone.");
        if (!this.Cleanup.ReleaseSpareGear)
            return;

        this.Number(
            "is the lowest gear level worth keeping spare pieces for",
            this.Cleanup.SpareGearLevel,
            0,
            100,
            v => this.Cleanup.SpareGearLevel = v,
            help: "Anything below is outgrown within hours. Jobs without a gear set still keep their best pieces. Set to 0 to keep the best piece at every level.",
            step: 5);
    }

    private void DrawPolicies()
    {
        ui.SectionTitle("By type of item", "What may happen automatically to items without a rule of their own. Protected items stay out of it either way.");
        this.Toggle("Include the armoury chest", this.Cleanup.IncludeArmoury, v => this.Cleanup.IncludeArmoury = v);
        this.Toggle(
            "Let go of gear that none of your jobs need any more",
            this.Cleanup.ReleaseOutgrownGear,
            v => this.Cleanup.ReleaseOutgrownGear = v,
            "Gear in your bags and armoury chest that is in no gear set, and that is no better than what your jobs already have. Blue, unique and high level gear is then no longer held back. "
            + "Jobs without a gear set count too, so save one for every job you play. Relics, gear for level 1, and gear that is melded, fully spiritbound, glamoured or fits into the armoire still stay.");
        this.Toggle(
            "Only desynthesize what can still raise your skill",
            this.Cleanup.DesynthOnlyForSkill,
            v => this.Cleanup.DesynthOnlyForSkill = v,
            $"Leaves gear alone once your skill is {AdvisorContext.DesynthSkillMargin} above its item level.");
        this.Toggle(
            "Desynthesize only when the materials are worth it",
            this.Cleanup.DesynthWhenWorthIt,
            v => this.Cleanup.DesynthWhenWorthIt = v,
            $"JunkAway learns from your own results. Once it has seen {DesynthYields.RunsNeeded} of the same item, or {DesynthYields.SimilarRunsNeeded} similar ones, it compares the materials with what vendors and your Grand Company pay. Has no effect while you only raise your skill.");
        var gilPerSeal = this.Cleanup.GilPerSeal;
        ImGui.SetNextItemWidth(130 * app.Scale);
        if (ImGui.InputFloat("##seal", ref gilPerSeal, 0.1f, 1f, "%.1f"))
        {
            this.Cleanup.GilPerSeal = Math.Clamp(gilPerSeal, 0, 1000);
            app.ConfigChanged();
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.Text("gil is what a company seal is worth to you");
        ui.Tooltip("Gear goes to your Grand Company when its seals are worth more than what a vendor pays.");
        ImGui.Dummy(ui.S(0, 2));

        using var table = ImRaii.Table("kinds", 6, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX, new Vector2(700 * app.Scale, 0));
        if (!table)
            return;

        ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Vendor", ImGuiTableColumnFlags.WidthFixed, 80 * app.Scale);
        ImGui.TableSetupColumn("Market", ImGuiTableColumnFlags.WidthFixed, 80 * app.Scale);
        ImGui.TableSetupColumn("Discard", ImGuiTableColumnFlags.WidthFixed, 80 * app.Scale);
        ImGui.TableSetupColumn("Seals", ImGuiTableColumnFlags.WidthFixed, 80 * app.Scale);
        ImGui.TableSetupColumn("Desynth", ImGuiTableColumnFlags.WidthFixed, 80 * app.Scale);
        ImGui.TableHeadersRow();

        foreach (var kind in ConfigurableKinds)
        {
            using var id = ImRaii.PushId((int)kind);
            var policy = this.Cleanup.PolicyFor(kind);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.Text(kind.Label());
            this.PolicyCell("vendor", policy.Vendor, v => policy.Vendor = v, Theme.Vendor, "Sell to a vendor when that is the best offer");
            this.PolicyCell("market", policy.Market, v => policy.Market = v, Theme.Market, "List on the market when it is worth it");
            this.PolicyCell("discard", policy.Discard, v => policy.Discard = v, Theme.Discard, "Throw away, but only if neither vendors nor players can buy it");
            if (!CleanupSettings.IsGearKind(kind))
                continue;
            this.PolicyCell("deliver", policy.Deliver, v => policy.Deliver = v, Theme.Deliver, "Hand in to your Grand Company when that beats the vendor");
            this.PolicyCell("desynth", policy.Desynth, v => policy.Desynth = v, Theme.Desynth, "Desynthesize instead of vendoring or handing in. Listing on the market still comes first.");
        }
    }

    private void PolicyCell(string id, bool value, Action<bool> set, Vector4 color, string help)
    {
        ImGui.TableNextColumn();
        using var check = ImRaii.PushColor(ImGuiCol.CheckMark, color);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, ui.S(4, 4));
        if (ImGui.Checkbox($"##{id}", ref value))
        {
            set(value);
            app.ConfigChanged();
        }

        ui.Tooltip(help);
    }

    private void DrawMarket()
    {
        var market = this.Cleanup.Market;
        ui.SectionTitle("When is listing worth it?");
        this.Number("Smallest payout per listing", market.MinimumProfit, 0, PriceAdvisor.MaxUnitPrice, v => market.MinimumProfit = v, "gil", "Keeps your retainer slots free for things that matter.", 500);
        this.Number("Never vendor items worth this much on the market", this.Cleanup.VendorGuard, 0, PriceAdvisor.MaxUnitPrice, v => this.Cleanup.VendorGuard = v, "gil", step: 1000);
        this.Number("Ignore prices older than", market.MaxDataAgeHours, 1, 24 * 30, v => market.MaxDataAgeHours = v, "hours");

        var sales = market.MinimumDailySales;
        ImGui.SetNextItemWidth(130 * app.Scale);
        if (ImGui.InputFloat("##sales", ref sales, 0.1f, 1f, "%.1f"))
        {
            market.MinimumDailySales = Math.Clamp(sales, 0, 10_000);
            app.ConfigChanged();
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.Text("At least this many sales per day");

        var advantage = market.VendorAdvantage;
        ImGui.SetNextItemWidth(130 * app.Scale);
        if (ImGui.InputFloat("##advantage", ref advantage, 0.1f, 1f, "%.1f"))
        {
            market.VendorAdvantage = Math.Clamp(advantage, 1, 100);
            app.ConfigChanged();
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.Text("At least this many times the vendor price");

        ui.SectionTitle("Asking price");
        ui.EnumCombo("##mode", market.UndercutMode, mode => mode switch
        {
            UndercutMode.Gil => "Undercut by a fixed amount",
            UndercutMode.Percent => "Undercut by a percentage",
            _ => "Match the lowest listing",
        }, mode =>
        {
            market.UndercutMode = mode;
            app.ConfigChanged();
        }, 240 * app.Scale);
        if (market.UndercutMode == UndercutMode.Gil)
            this.Number("Undercut by", market.UndercutGil, 0, 1_000_000, v => market.UndercutGil = v, "gil");
        if (market.UndercutMode == UndercutMode.Percent)
            this.Number("Undercut by", (int)market.UndercutPercent, 0, 50, v => market.UndercutPercent = v, "%");
        this.Number("Ignore listings below this share of the average sale", market.LowballPercent, 0, 100, v => market.LowballPercent = v, "%", "Someone selling far below value should not drag your price down.", 5);
        this.Number("Never ask for more than this share of the average sale", market.CeilingPercent, 100, 10_000, v => market.CeilingPercent = v, "%", step: 10);
        this.Number("Market tax", market.TaxPercent, 0, 10, v => market.TaxPercent = v, "%");

        ui.SectionTitle("Listings");
        this.Toggle("Check current listings in the game before confirming a price", this.Config.VerifyLivePrices, v => this.Config.VerifyLivePrices = v, "Takes a few seconds per item, but reacts to what other sellers did in the meantime.");
        this.Number("Largest stack per listing", market.ListingStackSize, 1, MarketPlanner.MaxStack, v => market.ListingStackSize = v);
        this.Number("Largest price drop when updating listings", market.MaxPriceDropPercent, 0, 100, v => market.MaxPriceDropPercent = v, "%", "Listings that would have to drop further keep their price, in case the market is being manipulated.", 5);
        this.Number("Listings per item and run", market.MaxListingsPerItem, 1, 20, v => market.MaxListingsPerItem = v);
        ImGui.Dummy(ui.S(0, 4));
        Widgets.Wrapped("Prices come from Universalis for your home world, the only place where your retainers can sell. Only item numbers and the world are sent.", Theme.Faint);
    }

    private void DrawBehavior()
    {
        ui.SectionTitle("Runs");
        this.Toggle("Ask before selling and listing", this.Config.ConfirmRuns, v => this.Config.ConfirmRuns = v, "Discarding, desynthesizing and handing in always ask.");
        this.Number("Pause between items", this.Config.ActionDelay, Configuration.MinimumActionDelay, 5000, v => this.Config.ActionDelay = v, "ms", "A little random variation is added on top.", 50);
        this.Toggle("Show buttons next to vendor and retainer windows", this.Config.ShowOverlay, v => this.Config.ShowOverlay = v);

        ui.SectionTitle("Automation");
        this.Toggle("Sell junk as soon as a vendor window opens", this.Config.SellWhenVendorOpens, v => this.Config.SellWhenVendorOpens = v, "Skips the confirmation. Has no effect in practice mode.");
        this.Toggle("Organize after every clean-up run", this.Config.OrganizeAfterCleanup, v => this.Config.OrganizeAfterCleanup = v);
        this.Toggle("Organize when changing zones", this.Config.OrganizeOnZoneChange, v => this.Config.OrganizeOnZoneChange = v);
        this.Toggle("Combine partial stacks when organizing", this.Config.MergeStacksBeforeOrganizing, v => this.Config.MergeStacksBeforeOrganizing = v);

        ui.SectionTitle("Storage");
        this.Toggle(
            "Start another stack when the stored ones are full",
            this.Config.StoreStartsNewStacks,
            v => this.Config.StoreStartsNewStacks = v,
            "Applies to storing duplicates with your retainers or in the saddlebag. When off, existing stacks are only filled up.");

        ui.SectionTitle("Commands");
        foreach (var (command, description) in Plugin.CommandHelp)
        {
            ImGui.Text(command);
            ImGui.SameLine(170 * app.Scale);
            Widgets.Text(description, Theme.Muted);
        }
    }
}
