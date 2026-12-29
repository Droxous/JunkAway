using Dalamud.Plugin.Ipc.Exceptions;

namespace JunkAway.Services;

/// <summary>Asks the AutoRetainer plugin to keep its hands off while JunkAway works with retainers.</summary>
internal sealed class AutoRetainer : IDisposable
{
    private bool pausedByUs;

    public void Pause()
    {
        try
        {
            if (this.pausedByUs || Svc.PluginInterface.GetIpcSubscriber<bool>("AutoRetainer.GetSuppressed").InvokeFunc())
                return;
            this.Set(true);
            this.pausedByUs = true;
        }
        catch (IpcError)
        {
            // Not installed, which is just as good.
        }
    }

    public void Resume()
    {
        if (!this.pausedByUs)
            return;

        this.pausedByUs = false;
        try
        {
            this.Set(false);
        }
        catch (IpcError)
        {
            // Unloaded in the meantime.
        }
    }

    public void Dispose() => this.Resume();

    private void Set(bool paused) => Svc.PluginInterface.GetIpcSubscriber<bool, object>("AutoRetainer.SetSuppressed").InvokeAction(paused);
}
