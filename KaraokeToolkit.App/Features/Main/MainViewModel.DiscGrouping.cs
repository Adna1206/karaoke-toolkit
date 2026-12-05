using System;
using System.IO;
using System.Threading.Tasks;
using KaraokeToolkit.App.Features.DiscGrouping;

namespace KaraokeToolkit.App.Features.Main;

public partial class MainViewModel
{
    internal Func<DiscGroupingViewModel, Task<DiscGroupingSubmission?>>? ConfigureDiscGroupingAsync { get; set; }

    private async Task ReviewDiscGroupingAsync()
    {
        try
        {
            foreach (string input in CurrentInputs)
                if (await CheckForRecoveryAsync(Directory.Exists(input) ? input : Path.GetDirectoryName(Path.GetFullPath(input))!,
                    recurse: Options.RecurseFolders))
                    return;

            IsBusy = true;
            if (ConfigureDiscGroupingAsync == null)
                throw new InvalidOperationException("The Disc ID grouping preview is unavailable.");
            var model = new DiscGroupingViewModel(CurrentInputs, Options.RecurseFolders);
            if (await ConfigureDiscGroupingAsync(model) is { } submission)
                await RunFileOperationAsync(discGrouping: submission);
        }
        catch (Exception error)
        {
            Status = "Could not open Disc ID grouping. " + error.Message;
            StatusOutcome = RunStatus.Failure;
        }
        finally { IsBusy = false; }
    }
}
