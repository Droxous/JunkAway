using JunkAway.Core;
using JunkAway.Game;

namespace JunkAway.Runners;

/// <summary>Hands gear in at the Grand Company for seals, through the open expert delivery window.</summary>
internal sealed class DeliveryRunner : Runner
{
    private readonly IReadOnlyList<Verdict> targets;
    private bool handingOver;

    public DeliveryRunner(IRunnerHost host, IReadOnlyList<Verdict> targets)
        : base(host, "Delivering for seals")
    {
        this.targets = targets;
        this.Total = targets.Count;
    }

    public override CleanupAction? Action => CleanupAction.Deliver;

    public override IEnumerable<float> Execute()
    {
        int? listed = null;
        foreach (var target in this.targets)
        {
            var stack = target.Stack;
            var seals = stack.Def.ExpertDeliverySeals;
            this.Status = stack.Def.Name;

            // The game may have taken another copy earlier, so any copy that is still there will do.
            if (!this.targets.Any(t => t.Stack.Def.Id == stack.Def.Id && this.Host.Revalidate(t, 1) is not null))
            {
                this.Skip(stack, "changed, unticked or protected since the run was planned");
                continue;
            }

            // The window lists items, not slots, so the game picks the copy.
            if (!this.Host.AllCopiesHave(stack.Def.Id, CleanupAction.Deliver))
            {
                this.Skip(stack, "you have another copy that should stay, and the game would choose between them");
                continue;
            }

            if (this.Practice)
            {
                this.Succeed(stack, CleanupAction.Deliver, 1, seals);
                yield return this.Pause;
                continue;
            }

            // After each delivery the list loads again. Until it got shorter, its positions are outdated.
            List<uint>? offers = null;
            foreach (var wait in WaitFor(() => (offers = GrandCompany.ReadOffers(this.Host.FindItem)) is not null && (listed is null || offers.Count < listed), 8))
                yield return wait;
            if (!GrandCompany.IsExpertDeliveryOpen)
                throw new RunAbortedException("The expert delivery window was closed");
            if (offers is null || (listed is not null && offers.Count >= listed))
                throw new RunAbortedException("The delivery list could not be read");

            var index = offers.IndexOf(stack.Def.Id);
            if (index < 0)
            {
                this.Skip(stack, "it is not on the list, maybe because of the filter in that window");
                continue;
            }

            if (!GrandCompany.HasRoomFor(seals))
                throw new RunAbortedException("You cannot carry more company seals, spend some first");
            if (GameUi.IsOpen("SelectYesno") || GameUi.IsOpen(GrandCompany.RewardWindow))
                throw new RunAbortedException("Another prompt is waiting for your answer");

            var before = InventoryReader.CountOf(stack.Def.Id);
            bool Gone() => InventoryReader.CountOf(stack.Def.Id) < before;
            var sealsBefore = GrandCompany.Seals;

            this.handingOver = true;
            GrandCompany.Select(index);
            var pressed = false;
            var refused = false;
            var end = DateTime.UtcNow.AddSeconds(10);
            while (!Gone() && !refused && DateTime.UtcNow < end)
            {
                yield return this.Pause;
                if (GameUi.IsOpen("SelectYesno"))
                    refused = GameUi.ConfirmPrompt(GrandCompany.HighQualityPrompt) == YesNoResult.Unexpected;
                else if (!pressed)
                    pressed = GrandCompany.Deliver();
            }

            if (!Gone())
            {
                this.CleanUp();
                this.Fail(stack, refused ? "the prompt was not the expected one" : "the Grand Company did not take it");
                yield return this.Pause;
                continue;
            }

            this.handingOver = false;
            listed = offers.Count;
            foreach (var wait in WaitFor(() => GrandCompany.Seals > sealsBefore, 1))
                yield return wait;
            this.Succeed(stack, CleanupAction.Deliver, 1, GrandCompany.Seals > sealsBefore ? GrandCompany.Seals - sealsBefore : seals);
            yield return this.Pause;
        }
    }

    public override void CleanUp()
    {
        if (!this.handingOver)
            return;

        this.handingOver = false;
        GameUi.DeclinePrompt();
        GameUi.Close(GrandCompany.RewardWindow);
    }
}
