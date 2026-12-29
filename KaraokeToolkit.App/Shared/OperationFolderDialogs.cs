using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.App.Shared;

internal static class OperationFolderDialogs
{
    // A modal child cannot start a recovery on its disabled owner.
    internal static async Task<OperationFolderLease?> ReserveForDialogAsync(this OperationFolderAccess access,
        IEnumerable<string> folders, Action<string> warn)
    {
        try
        {
            var (lease, pending) = await access.ReserveAsync([], folders);
            if (pending.Count != 0)
                warn("An interrupted run uses this folder. Close this dialog and choose File → Check for interrupted runs…");
            return lease;
        }
        catch (OperationFolderInUseException error)
        {
            warn(error.Message);
            return null;
        }
    }
}
