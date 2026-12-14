using KaraokeToolkit.App.Features.FilenameRename;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.Reporting;
using System;
using System.IO;
using System.Threading.Tasks;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;

namespace KaraokeToolkit.App.Features.Main;

public partial class MainViewModel
{
    internal Func<FilenameRenameViewModel, Task<FilenameRenameSubmission?>>? ConfigureFilenameRenameAsync { get; set; }

    private async Task RunFilenameRenameAsync()
    {
        bool trackIdSeparator = SelectedOperation?.IsTrackIdSeparator == true;
        bool cleanup = SelectedOperation?.Action == Core.Execution.OperationId.CleanUpFilenames;
        string title = SelectedOperation?.Label ?? "Rename by Filename Pattern";
        ProcessingRun? run = null;
        try
        {
            foreach (string input in CurrentInputs)
                if (await CheckForRecoveryAsync(Directory.Exists(input) ? input : Path.GetDirectoryName(Path.GetFullPath(input))!))
                    return;

            if (ConfigureFilenameRenameAsync == null) throw new InvalidOperationException("The rename preview is unavailable.");
            IsBusy = true;
            var model = new FilenameRenameViewModel(CurrentInputs, Options.RecurseFolders,
                trackIdSeparator || cleanup ? [] : store.LoadTaggingPatterns(), trackIdSeparator, cleanup ? store.LoadCleanup() : null);
            var submission = await ConfigureFilenameRenameAsync(model);
            if (submission == null) return;

            if (submission.Request.Cleanup is { } settings) store.Save(cleanup: settings);
            run = BeginRun(title, "Preparing recovery for renames…", isIndeterminate: true);
            var result = await new FilenameRenameService(recovery).ApplyAsync(submission.Request, submission.Plan,
                MoveRecoveryVerification, SaveResumableRun, run.Progress, run.Token, CheckTiming, RecoveryVerification, Options);
            run.StopProgress();
            LastReport = CompletionReport.FromConversion(title, result) with { ReportType = "Filename Rename Report" };
            ActivityLog.Complete(result);
            Status = $"{(result.Cancelled ? "Rename cancelled" : "Rename finished")} · {result.Succeeded} renamed · {result.Skipped} skipped · {result.Failed} failed";
            StatusOutcome = RunStatusSummary.From(result);
            if (!result.Cancelled) Progress = TotalProgress = 100;
            ActivityLog.AppendIssues(result.Files);
            ActivityLog.Add(Status);
        }
        catch (OperationCanceledException)
        {
            Status = "Rename cancelled.";
            StatusOutcome = RunStatus.Neutral;
        }
        catch (Exception error)
        {
            Status = "Rename stopped. " + error.Message;
            StatusOutcome = RunStatus.Failure;
            if (run != null)
                LastReport = new(title, DateTimeOffset.Now, false, [new(FolderPath, "Failed", error.Message, [])])
                    { ReportType = "Filename Rename Report" };
        }
        finally
        {
            EndRun(run);
            try { RecoveryAvailable = recovery.Find().Count > 0; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}
