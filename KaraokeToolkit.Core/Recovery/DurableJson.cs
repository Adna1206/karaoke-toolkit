using System.Text.Json;

namespace KaraokeToolkit.Core.Recovery;

internal static class DurableJson
{
    // Human-readable checkpoints must not depend on enum member ordering.
    internal static System.Text.Json.JsonSerializerOptions Settings { get; } = new()
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false) }
    };

    internal static void Write<T>(string path, T value)
    {
        string temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, value, Settings);
            stream.Flush(flushToDisk: true);
        }
        // Windows readers/scanners can briefly deny replacement. Keep the old journal
        // intact and retry only the atomic rename; never fall back to an in-place write.
        Retry(() => File.Move(temporary, path, overwrite: true));
    }

    internal static void Delete(string path) => Retry(() => File.Delete(path));

    private static void Retry(Action action)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { action(); return; }
            catch (Exception error) when (attempt < 4 && (error is IOException or UnauthorizedAccessException))
            { Thread.Sleep(25 * (attempt + 1)); }
        }
    }
}
