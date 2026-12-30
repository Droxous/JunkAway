using System.IO;
using System.Text.Json;

namespace JunkAway.Services;

/// <summary>Something the plugin remembers in a file of its own.</summary>
internal sealed class JsonFile<T>(string path)
    where T : class, new()
{
    public T Load()
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? new T();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Svc.Log.Warning(ex, $"Could not read {Path.GetFileName(path)}, starting over");
        }

        return new T();
    }

    public void Save(T value)
    {
        try
        {
            // In two steps, so that a crash in between cannot leave half a file behind.
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(value));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Svc.Log.Warning(ex, $"Could not save {Path.GetFileName(path)}");
        }
    }
}
