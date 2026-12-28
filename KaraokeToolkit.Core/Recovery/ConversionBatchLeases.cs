using KaraokeToolkit.Core.Conversion;

namespace KaraokeToolkit.Core.Recovery;

/// <summary>Retains the exclusive journal and source-folder handles between serial passes.
/// A second window cannot recover a queued job or briefly acquire its folder while the
/// owner is resuming. Closing the batch or losing the process releases both leases.</summary>
internal sealed class ConversionBatchLeases : IDisposable
{
    private readonly Dictionary<string, (FileStream Journal, FileStream Folder)> waiting = new(InputSelection.Paths);

    internal void Hold(string journal, FileStream lease, FileStream rootLease) => waiting.Add(journal, (lease, rootLease));

    internal (FileStream Journal, FileStream Folder)? Take(string journal) =>
        waiting.Remove(journal, out var leases) ? leases : null;

    public void Dispose()
    {
        foreach (var leases in waiting.Values)
        {
            leases.Journal.Dispose();
            leases.Folder.Dispose();
        }
        waiting.Clear();
    }
}
