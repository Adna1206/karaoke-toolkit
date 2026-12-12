using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using KaraokeToolkit.App.Features.AudioGain;
using KaraokeToolkit.App.Features.AudioTempo;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Reporting;
using KaraokeToolkit.Core.Audio.Adjustment;

namespace KaraokeToolkit.App.Features.Main;

public partial class MainViewModel
{
    internal Func<Task<string?>>? PickAudioGainDestinationAsync { get; set; }
    internal Func<AudioGainViewModel, Task<AudioGainPlan?>>? ConfigureAudioGainAsync { get; set; }
    internal Func<AudioTempoViewModel, Task<AudioGainPlan?>>? ConfigureAudioTempoAsync { get; set; }

    private async Task RunAudioGainAsync(RecoveryJob? job = null)
    {
        var savedOperation = job?.OperationId == OperationId.ChangeVideoTempo ? OperationId.ChangeAudioTempo :
            job?.OperationId ?? (job?.Action == "Change Audio Key" ? OperationId.ChangeAudioKey : OperationId.NormalizeAudioGain);
        var operation = job == null ? SelectedOperation! : Operations.Single(choice => choice.Definition.Operation == savedOperation);
        string title = operation.Label;
        var (action, reportType) = operation.Definition.Operation switch
        {
            OperationId.ChangeAudioTempo => ("Tempo change", "Tempo Report"),
            OperationId.ChangeAudioKey => ("Key change", "Audio Key Report"),
            _ => ("Audio gain", "Audio Gain Report")
        };
        ProcessingRun? run = null;
        IsBusy = true;
        try
        {
            AudioGainPlan? plan = null;
            if (job == null)
            {
                string? outputFolder = null;
                if (operation.IsAudioGain)
                {
                    if (PickAudioGainDestinationAsync == null)
                        throw new InvalidOperationException("The output folder picker is unavailable.");
                    outputFolder = await PickAudioGainDestinationAsync();
                    if (outputFolder == null) return;
                }
                bool tempo = operation.IsAudioTempo;
                if (tempo && ConfigureAudioTempoAsync is { } reviewTempo)
                    plan = await reviewTempo(new(CurrentInputs, Options.RecurseFolders, outputFolder, OverwritePolicy));
                else if (!tempo && ConfigureAudioGainAsync is { } reviewGain)
                    plan = await reviewGain(new(CurrentInputs, Options.RecurseFolders, outputFolder, operation.IsAudioKey, OverwritePolicy));
                else throw new InvalidOperationException("The audio preview is unavailable.");
                if (plan == null) return;
            }
            else SelectedOperation = operation;

            string media = operation.IsAudioTempo ? "media" : "audio";
            run = BeginRun(job == null ? title : "Recovery — " + title,
                job == null ? $"Preparing {media} copies…" : $"Checking interrupted {media} processing…", isIndeterminate: true);
            IsRecoveryMode = job != null;
            if (job != null) RecoveryMessage = $"Recovery mode — resuming the approved {media} plan.";
            var service = new AudioGainService(recovery);
            ResolveOutputConflicts? review = ResolveConflictsAsync is { } resolve
                ? (conflicts, token) => run.WithEstimatePausedAsync(() => resolve(conflicts, token)) : null;
            var result = job == null
                ? await service.ApplyAsync(plan!, run.Progress, run.Token, review)
                : await service.ResumeAsync(job, run.Progress, run.Token, review);
            run.StopProgress();
            LastReport = CompletionReport.FromConversion(title, result) with { ReportType = reportType };
            ActivityLog.Complete(result);
            Status = $"{action} {(result.Cancelled ? "cancelled" : "finished")} · {result.Succeeded} copied · {result.Skipped} skipped · {result.Failed} failed";
            StatusOutcome = RunStatusSummary.From(result);
            if (!result.Cancelled) Progress = TotalProgress = 100;
            ActivityLog.AppendIssues(result.Files);
            ActivityLog.Add(Status);
        }
        catch (OperationCanceledException)
        {
            Status = action + " cancelled.";
            StatusOutcome = RunStatus.Neutral;
        }
        catch (Exception error)
        {
            Status = action + " stopped. " + error.Message;
            StatusOutcome = RunStatus.Failure;
            if (run != null)
                LastReport = new(title, DateTimeOffset.Now, false, [new(FolderPath, "Failed", error.Message, [])]) { ReportType = reportType };
        }
        finally
        {
            EndRun(run);
            try
            {
                RecoveryAvailable = recovery.Find().Count > 0;
                RecoveryMessage = RecoveryAvailable ? "An interrupted run remains. Use Recover to review it." : "";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}
