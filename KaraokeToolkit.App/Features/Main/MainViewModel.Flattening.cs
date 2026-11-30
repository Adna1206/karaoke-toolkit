using System;
using System.Threading.Tasks;
using KaraokeToolkit.App.Features.Flattening;
using KaraokeToolkit.Core.FileOperations.Flattening;

namespace KaraokeToolkit.App.Features.Main;

public partial class MainViewModel
{
    internal Func<FlattenViewModel, Task<FlattenSubmission?>>? ConfigureFlatteningAsync { get; set; }

    private async Task ReviewFlatteningAsync()
    {
        IsBusy = true;
        try
        {
            if (ConfigureFlatteningAsync == null) throw new InvalidOperationException("The flatten preview is unavailable.");
            var model = new FlattenViewModel(CurrentInputs, new FolderFlatteningService(recovery));
            if (await ConfigureFlatteningAsync(model) is { } submission)
                await RunFileOperationAsync(flatten: submission);
        }
        catch (Exception error)
        {
            Status = "Could not open Flatten Folders. " + error.Message;
            StatusOutcome = RunStatus.Failure;
        }
        finally { IsBusy = false; }
    }
}
