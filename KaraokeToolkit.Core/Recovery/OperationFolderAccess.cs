using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.FileOperations;

namespace KaraokeToolkit.Core.Recovery;

/// <summary>Reserve all folders before checking for pending recovery, so another client
/// cannot start between the check and the operation. Release them before prompting.</summary>
public sealed class OperationFolderAccess(RecoveryStore recovery)
{
    public Task<(OperationFolderLease? Lease, IReadOnlyList<RecoveryJob> Pending)> ReserveAsync(
        IReadOnlyList<string> inputs, IEnumerable<string>? destinations = null, bool recurse = false,
        bool checkRecovery = true, OperationFolderLease? existing = null, CancellationToken token = default) => Task.Run(() =>
    {
        var folders = OperationFolderLease.InputFolders(inputs).Concat(destinations ?? []).ToArray();
        var lease = existing ?? OperationFolderLease.Acquire(folders, readOnly: !checkRecovery);
        try
        {
            existing?.Include(folders);
            token.ThrowIfCancellationRequested();
            IReadOnlyList<RecoveryJob> jobs = checkRecovery ? recovery.FindOverlapping(folders, recurse, token) : [];
            token.ThrowIfCancellationRequested();
            if (jobs.Count == 0) return ((OperationFolderLease?)lease, jobs);
            lease.Dispose();
            return (null, jobs);
        }
        catch { lease.Dispose(); throw; }
    }, token);

    /// <summary>Unattended callers cannot choose a recovery job in a dialog.</summary>
    internal async Task<OperationFolderLease> RequireAsync(IReadOnlyList<string> inputs,
        IEnumerable<string>? destinations, bool recurse, bool checkRecovery, CancellationToken token)
    {
        var (lease, pending) = await ReserveAsync(inputs, destinations, recurse, checkRecovery, token: token);
        return lease ?? throw new IOException($"Recover interrupted work in '{pending[0].Folder}' before changing files.");
    }

    internal Task<OperationFolderLease> RequireAsync(OperationRequest request, CancellationToken token)
    {
        bool recurse = request.Options.RecurseFolders || request.OperationId is OperationId.OrganizeFiles
            or OperationId.OrganizeFolders or OperationId.FlattenOneLayer or OperationId.FlattenAllLayers
            or OperationId.QuarantineInvalid || request.OperationId == OperationId.GroupByTrackId && request.Grouping.Recurse;
        bool changesFiles = request.OperationId is not (OperationId.ValidateKaraoke or OperationId.PreviewTags);
        return RequireAsync(request.Inputs, Destinations(request), recurse, changesFiles, token);
    }

    internal static IEnumerable<string> Folders(OperationRequest request) =>
        OperationFolderLease.InputFolders(request.Inputs).Concat(Destinations(request));

    private static IEnumerable<string> Destinations(OperationRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.OutputFolder)) yield return request.OutputFolder;
        if (request.OperationId != OperationId.RestoreQuarantined) yield break;
        foreach (string manifest in request.Inputs)
        {
            string root;
            try { root = QuarantineService.RestoreRoot(manifest); }
            catch (IOException) { continue; } // Invalid manifests remain per-item failures in the restore service.
            yield return root;
        }
    }
}
