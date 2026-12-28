using KaraokeToolkit.Core.Conversion;

namespace KaraokeToolkit.Core.Recovery;

/// <summary>Reserves directory trees for a desktop, CLI or MCP operation.</summary>
/// <remarks>Each root needs an exclusive handle and each ancestor a shared handle.
/// Siblings can run concurrently. Shared paths use server handles. The OS
/// releases them on exit. The presence of a lock file alone never blocks a run.</remarks>
public sealed class OperationFolderLease : IDisposable
{
    private readonly Dictionary<string, FileStream> handles = new(InputSelection.Paths);
    private readonly HashSet<string> roots = new(InputSelection.Paths);
    private readonly bool readOnly;
    private bool disposed;

    private OperationFolderLease(bool readOnly) => this.readOnly = readOnly;

    /// <summary>File selections include their containing directory for companions and outputs.
    /// A vanished input must never expand the selection to its parent.</summary>
    public static string[] InputFolders(IEnumerable<string> inputs) => inputs
        .Select(path => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(path)))
        .Select(path => File.Exists(path) ? Path.GetDirectoryName(path) ?? path : path)
        .Distinct(InputSelection.Paths).ToArray();

    public static OperationFolderLease Acquire(IEnumerable<string> folders, bool readOnly = false)
    {
        var lease = new OperationFolderLease(readOnly);
        lease.Include(folders);
        return lease;
    }

    /// <summary>Report exports can target a separate directory after processing has finished.</summary>
    public static OperationFolderLease AcquireForFile(string path) =>
        Acquire([Path.GetDirectoryName(SharedStorage.FullPath(path)) ?? throw new ArgumentException("Choose a file path.")]);

    /// <summary>Include destinations chosen in a preview before starting work.
    /// On failure the entire reservation is released and the launch must stop.</summary>
    public void Include(IEnumerable<string> folders)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        try
        {
            foreach (string root in folders.Select(path => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(path)))
                .Distinct(InputSelection.Paths).Order(InputSelection.Paths))
            {
                if (root.Split(Path.DirectorySeparatorChar).Contains(SharedStorage.DirectoryName, InputSelection.Paths))
                    throw new IOException("The shared lock and recovery directory is reserved for the toolkit.");
                if (roots.Contains(root) || Covered(root)) continue;
                var ancestors = new Stack<string>();
                for (string? parent = Path.GetDirectoryName(root); parent != null; parent = Path.GetDirectoryName(parent))
                {
                    if (handles.ContainsKey(parent)) break;
                    ancestors.Push(parent);
                }
                RunSession.CheckPlainPath(root);
                while (ancestors.TryPop(out string? ancestor)) Lock(ancestor, shared: true);
                // A destination can contain one or more previously selected inputs.
                // A failed upgrade aborts the launch before the first mutation.
                if (handles.Remove(root, out var intent)) intent.Dispose();
                Lock(root, shared: false);
                roots.Add(root);
            }
        }
        catch { Dispose(); throw; }
    }

    internal void RequireCoverage(IEnumerable<string> folders)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        foreach (string path in folders)
        {
            string folder = Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(path));
            if (!roots.Contains(folder) && !Covered(folder))
                throw new InvalidOperationException($"The operation did not reserve '{folder}'.");
        }
    }

    private bool Covered(string folder)
    {
        for (string? parent = Path.GetDirectoryName(folder); parent != null; parent = Path.GetDirectoryName(parent))
            if (roots.Contains(parent)) return true;
        return false;
    }

    private void Lock(string folder, bool shared)
    {
        try
        {
            handles.Add(folder, FileTransaction.AcquireLease(folder, "operation-", shared ? FileShare.ReadWrite : FileShare.None, readOnly));
        }
        // Only sharing/lock violations (Windows) or EAGAIN (Unix) mean contention.
        catch (IOException error) when (IsContention(error))
        {
            throw new OperationFolderInUseException(folder, error);
        }
    }

    internal static bool IsContention(IOException error) => OperatingSystem.IsWindows()
        ? (error.HResult & 0xffff) is 32 or 33 : (error.HResult & 0xffff) is 11 or 35;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var handle in handles.Values) handle.Dispose();
        handles.Clear();
    }
}

public sealed class OperationFolderInUseException : IOException
{
    internal OperationFolderInUseException(string folder, IOException inner)
        : base($"A running or paused operation is using '{folder}' or a folder inside it. " +
            "Finish or stop that operation, or choose a different folder.", inner) => Folder = folder;

    public string Folder { get; }
}
