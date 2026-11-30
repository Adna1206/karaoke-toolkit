using System.Text.Json;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.FileOperations;

public sealed partial class QuarantineService
{
    /// <summary>Verifies quarantined content and unoccupied restore destinations without moving files.</summary>
    /// <returns>The original paths that restoration would recreate; this snapshot does not reserve them.</returns>
    public IReadOnlyList<string> PlanRestore(string manifestPath)
    {
        RunSession.CheckPlainPath(manifestPath);
        var manifest = JsonSerializer.Deserialize<QuarantineManifest>(File.ReadAllText(manifestPath)) ?? throw new IOException("Empty Damaged manifest.");
        var paths = Resolve(manifestPath, manifest);
        foreach (var item in paths)
        {
            RequireHash(item.Destination, item.Hash);
            if (File.Exists(item.Original) || Directory.Exists(item.Original)) throw new IOException("Restore destination already exists: " + item.Original);
        }
        return paths.Select(p => p.Original).ToArray();
    }
}
