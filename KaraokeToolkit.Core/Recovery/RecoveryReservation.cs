namespace KaraokeToolkit.Core.Recovery;

/// <summary>Owns the saved inputs and destinations while one selected journal is
/// rechecked and resumed or abandoned. An expired selection has no current job.</summary>
public sealed class RecoveryReservation : IDisposable
{
    private readonly OperationFolderLease folders;
    private readonly RecoveryJob? current;
    private bool disposed;

    private RecoveryReservation(OperationFolderLease folders, RecoveryJob? current)
        => (this.folders, this.current) = (folders, current);

    public RecoveryJob? Current
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return current;
        }
    }

    public static Task<RecoveryReservation> AcquireAsync(string journal, CancellationToken token = default) =>
        Task.Run(() =>
        {
            string path = SharedStorage.FullPath(journal);
            string? directory = Path.GetDirectoryName(path);
            string? prefix = Path.GetFileName(path) switch
            {
                "run.json" => ".karaoke-job-run-",
                "workflow.json" => ".karaoke-job-workflow-",
                _ => null
            };
            if (prefix == null || directory == null || !Path.GetFileName(directory).StartsWith(prefix, StringComparison.Ordinal)
                || Path.GetDirectoryName(directory) is not { } root)
                throw new ArgumentException("Invalid recovery journal location.");

            // Reserve the journal's root first so a competing resume gets a clear
            // folder conflict even while the active run hides its journal.
            var folders = OperationFolderLease.Acquire([root]);
            try
            {
                var current = RecoveryStore.Recheck(path);
                if (current != null) folders.Include(RecoveryStore.GetFolders(current));
                token.ThrowIfCancellationRequested();
                return new RecoveryReservation(folders, current);
            }
            catch { folders.Dispose(); throw; }
        }, token);

    public void Dispose()
    {
        disposed = true;
        folders.Dispose();
    }
}
