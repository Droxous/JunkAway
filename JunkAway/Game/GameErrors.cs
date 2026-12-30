using Dalamud.Game.Text.SeStringHandling;

namespace JunkAway.Game;

/// <summary>Remembers the last red message on the screen, as that is where the game says why it refused something.</summary>
internal static class GameErrors
{
    private static (DateTime Time, string Text) last;

    public static void Start() => Svc.Toasts.ErrorToast += OnError;

    public static void Stop() => Svc.Toasts.ErrorToast -= OnError;

    public static string? Since(DateTime time) => last.Time >= time && last.Text.Length > 0 ? last.Text : null;

    private static void OnError(ref SeString message, ref bool isHandled) => last = (DateTime.UtcNow, message.TextValue.Trim());
}
