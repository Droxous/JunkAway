using Dalamud.Plugin.Ipc;

namespace JunkAway.Services;

/// <summary>What other plugins can ask of this one. The README lists it.</summary>
internal sealed class Endpoints : IDisposable
{
    private const string Prefix = "JunkAway.";
    private const int Version = 3;

    private readonly List<ICallGateProvider> gates = [];

    public Endpoints(App app)
    {
        this.Offer("ApiVersion", () => Version);
        this.Offer("IsBusy", () => app.IsBusy);
        this.Offer("Sell", () =>
        {
            var (answer, message) = app.SellForPlugin();
            return ((int)answer, message);
        });
        this.Offer("PreviewSale", () =>
        {
            var (answer, stacks, message) = app.PreviewSale();
            return ((int)answer, stacks, message);
        });
        this.Offer("KeepItems", (uint[] items) =>
        {
            app.KeepForPlugin(items);
            return true;
        });
        this.Offer("GetStatus", () =>
        {
            var sale = app.LastSale;
            return ((int)sale.State, sale.Done, sale.Skipped, sale.Total, sale.Message);
        });
        this.Offer("Stop", app.StopForPlugin);
    }

    public void Dispose()
    {
        foreach (var gate in this.gates)
            gate.UnregisterFunc();
        this.gates.Clear();
    }

    private void Offer<T>(string name, Func<T> answer)
    {
        var gate = Svc.PluginInterface.GetIpcProvider<T>(Prefix + name);
        gate.RegisterFunc(() => OnFramework(answer));
        this.gates.Add(gate);
    }

    private void Offer<TIn, TOut>(string name, Func<TIn, TOut> answer)
    {
        var gate = Svc.PluginInterface.GetIpcProvider<TIn, TOut>(Prefix + name);
        gate.RegisterFunc(value => OnFramework(() => answer(value)));
        this.gates.Add(gate);
    }

    private static T OnFramework<T>(Func<T> answer) =>
        Svc.Framework.IsInFrameworkUpdateThread ? answer() : Svc.Framework.RunOnFrameworkThread(answer).GetAwaiter().GetResult();
}
