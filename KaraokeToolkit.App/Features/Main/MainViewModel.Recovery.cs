using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.App.Features.Main;

public partial class MainViewModel
{
    private IReadOnlyList<RecoveryJob> knownJobs = [];
    internal Func<IReadOnlyList<RecoveryJob>, Task<(RecoveryJob Job, RecoveryChoice Choice)>>? ChooseRecoveryAsync { get; set; }

    [RelayCommand]
    private async Task CheckRecoveryAsync()
    {
        if (await CheckForRecoveryAsync(includeSelection: true)) return;
        StatusOutcome = RunStatus.Neutral;
        Status = "No interrupted runs found.";
    }

    internal Task CheckForRecoveryOnStartupAsync() =>
        CheckForInterruptedRunsOnStartup ? CheckForRecoveryAsync() : Task.CompletedTask;

    public async Task<bool> CheckForRecoveryAsync(string? folder = null, bool? recurse = null, bool includeSelection = false)
    {
        if (IsBusy) return true;
        IsBusy = true;
        ShowRecoveryCheckProgress = true;
        IReadOnlyList<RecoveryJob> jobs;
        try
        {
            var selection = includeSelection && !string.IsNullOrWhiteSpace(FolderPath) ? CurrentInputs : [];
            jobs = await Task.Run(() =>
            {
                if (folder != null) return recovery.FindOverlapping([folder], recurse ?? Options.RecurseFolders);
                var discovered = recovery.FindOverlapping(OperationFolderLease.InputFolders(selection), recurse: true);
                return recovery.FindIncluding([.. knownJobs, .. discovered]);
            });
            if (folder == null) knownJobs = jobs;
        }
        catch (Exception error)
        {
            StatusOutcome = RunStatus.Failure;
            Status = "Could not inspect recovery files. " + error.Message;
            return true;
        }
        finally
        {
            ShowRecoveryCheckProgress = false;
            IsBusy = false;
        }
        if (jobs.Count == 0)
        {
            if (folder == null) SetRecoveryCount(0);
            return false;
        }
        await OfferRecoveryAsync(jobs);
        return true;
    }

    private async Task RefreshRecoveryAsync()
    {
        try
        {
            knownJobs = await Task.Run(() => recovery.FindIncluding(knownJobs));
            SetRecoveryCount(knownJobs.Count);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An unavailable index must not obscure the outcome of a completed operation.
        }
    }

    private void SetRecoveryCount(int count)
    {
        RecoveryAvailable = count > 0;
        RecoveryMessage = count switch
        {
            0 => "",
            1 => "Recovery available for one interrupted run.",
            _ => $"Recovery available for {count} interrupted runs."
        };
    }

    // Release discovery locks while the user decides. The chosen job may have been
    // claimed, completed or abandoned by another client while the dialog was open.
    private async Task OfferRecoveryAsync(IReadOnlyList<RecoveryJob> jobs)
    {
        // Include folder-only discoveries the next time File > Recover is opened.
        knownJobs = jobs.Concat(knownJobs).DistinctBy(job => job.JournalPath).ToArray();
        SetRecoveryCount(jobs.Count);
        StatusOutcome = RunStatus.Warning;
        Status = RecoveryMessage;
        bool refresh = false;
        try
        {
            var ordered = jobs.OrderBy(job => job.Problem != null)
                .ThenBy(job => job.Folder, StringComparer.OrdinalIgnoreCase)
                .ThenBy(job => job.Action, StringComparer.OrdinalIgnoreCase)
                .ThenBy(job => job.JournalPath, StringComparer.Ordinal).ToArray();
            RecoveryJob selected;
            RecoveryChoice choice;
            if (ChooseRecoveryAsync != null)
                (selected, choice) = await ChooseRecoveryAsync(ordered);
            else if (ordered.Length == 1 && ConfirmRecoveryAsync != null)
            {
                selected = ordered[0];
                choice = await ConfirmRecoveryAsync(selected);
            }
            else return;
            if (choice == RecoveryChoice.Later || !ordered.Contains(selected)) return;
            if (choice == RecoveryChoice.Resume && selected.Problem != null)
            {
                Status = selected.Problem;
                return;
            }
            refresh = true;
            IsBusy = true;
            ShowRecoveryCheckProgress = true;
            using var reservation = await RecoveryReservation.AcquireAsync(selected.JournalPath);
            var current = reservation.Current;
            if (current == null)
            {
                StatusOutcome = RunStatus.Warning;
                Status = "That run is no longer available. Use File → Recover interrupted runs to check again.";
                return;
            }
            if (choice == RecoveryChoice.Abandon)
            {
                await Task.Run(() => recovery.Abandon(current));
                StatusOutcome = RunStatus.Warning;
                Status = "Interrupted run abandoned. Recovery files were kept.";
                return;
            }
            if (current.Problem != null)
            {
                StatusOutcome = RunStatus.Warning;
                Status = current.Problem;
                return;
            }
            ShowRecoveryCheckProgress = false;
            IsBusy = false;
            if (current.Kind == RecoveryKind.Recipe) await ResumeRecipeAsync(current);
            else if (current.Kind == RecoveryKind.Tagging) await RunTaggingAsync(current);
            else if (current.Kind == RecoveryKind.FileMoves) await RunFileOperationAsync(reservation);
            else if (current.Kind == RecoveryKind.TrackGrouping) await RunTrackGroupingAsync(reservation);
            else if (current.Kind == RecoveryKind.AudioGain) await RunAudioGainAsync(current);
            else await ExecuteAsync(current);
            // FinishFileRunAsync already refreshed the queue before leaving the busy state.
            refresh = false;
        }
        catch (OperationFolderInUseException error) { await ReportAccessProblemAsync(error); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            StatusOutcome = RunStatus.Warning;
            Status = "The interrupted run or one of its folders is no longer available. " + error.Message;
        }
        catch (Exception error)
        {
            StatusOutcome = RunStatus.Failure;
            Status = "Recovery stopped. " + error.Message;
        }
        finally
        {
            ShowRecoveryCheckProgress = false;
            if (refresh) await RefreshRecoveryAsync();
            IsBusy = false;
        }
    }
}
