using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.App.Features.Main;

public partial class MainViewModel
{
    internal Func<string, Task>? ShowFolderInUseAsync { get; set; }
    internal OperationFolderAccess FolderAccess { get; }

    internal Task<OperationFolderLease?> ReserveRestoreAsync(string manifest) =>
        ReserveInputsAsync([Core.FileOperations.QuarantineService.RestoreRoot(manifest)]);

    // The caller holds the reservation across the preview, processing, pauses and review.
    // Recovery gets a fresh reservation based on its journal, never the current selection.
    private async Task<OperationFolderLease?> ReserveInputsAsync(IReadOnlyList<string> inputs,
        bool checkRecovery = true, bool? recurse = null, IEnumerable<string>? destinations = null)
    {
        if (IsBusy) return null;
        IsBusy = true;
        ShowRecoveryCheckProgress = checkRecovery;
        IReadOnlyList<RecoveryJob> jobs;
        try
        {
            OperationFolderLease? lease;
            (lease, jobs) = await FolderAccess.ReserveAsync(inputs, destinations,
                recurse ?? Options.RecurseFolders, checkRecovery);
            if (lease != null) return lease;
        }
        catch (Exception error)
        {
            await ReportAccessProblemAsync(error);
            return null;
        }
        finally
        {
            ShowRecoveryCheckProgress = false;
            IsBusy = false;
        }

        await OfferRecoveryAsync(jobs);
        return null;
    }

    private async Task<bool> IncludeDestinationAsync(OperationFolderLease lease, string destination)
    {
        try
        {
            var (_, jobs) = await FolderAccess.ReserveAsync([], [destination], existing: lease);
            if (jobs.Count == 0) return true;
            IsBusy = false;
            await OfferRecoveryAsync(jobs);
            return false;
        }
        catch (Exception error)
        {
            await ReportAccessProblemAsync(error);
            return false;
        }
    }

    private async Task ReportAccessProblemAsync(Exception error)
    {
        ShowRecoveryCheckProgress = false;
        if (error is OperationFolderInUseException busy)
        {
            StatusOutcome = RunStatus.Warning;
            Status = busy.Message;
            if (ShowFolderInUseAsync != null) await ShowFolderInUseAsync(busy.Folder);
            return;
        }
        StatusOutcome = RunStatus.Failure;
        Status = "Could not check the operation folders. " + error.Message;
    }
}
