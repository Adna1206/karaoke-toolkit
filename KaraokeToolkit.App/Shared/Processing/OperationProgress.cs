using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KaraokeToolkit.Core.Conversion;

namespace KaraokeToolkit.App.Shared.Processing;

internal enum RunPauseState { Inactive, Running, Pausing, Paused }

/// <summary>Reusable progress display and controls for one operation at a time.
/// Each host supplies its own status sink, start workflow and completion report.</summary>
public sealed partial class OperationProgress : ObservableObject
{
    private readonly Action<string> setStatus;
    private ProcessingRun? activeRun;

    public OperationProgress(Action<string> setStatus)
    {
        this.setStatus = setStatus;
        ActivityLog = new(() => activeRun?.Elapsed);
    }

    public RunActivity ActivityLog { get; }
    public bool IsActive => activeRun != null;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(StopCommand)), NotifyPropertyChangedFor(nameof(ShowPreparation))]
    public partial bool CancelRequested { get; private set; }
    [ObservableProperty] public partial string Title { get; private set; } = "";
    [ObservableProperty] public partial string Source { get; private set; } = "";
    [ObservableProperty] public partial int ItemPercent { get; private set; }
    [ObservableProperty] public partial int TotalPercent { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowPreparation))]
    public partial bool IsIndeterminate { get; internal set; }
    public bool ShowPreparation => IsIndeterminate && !IsPaused && !CancelRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPauseButton), nameof(CanResume), nameof(PauseAction))]
    [NotifyPropertyChangedFor(nameof(PauseHint), nameof(PauseMessage))]
    [NotifyCanExecuteChangedFor(nameof(TogglePauseCommand))]
    internal partial RunPauseState PauseState { get; private set; }

    public bool ShowPauseButton => PauseState != RunPauseState.Inactive;
    public bool IsPaused => PauseState == RunPauseState.Paused;
    public bool CanResume => PauseState is RunPauseState.Pausing or RunPauseState.Paused;
    public ButtonAction PauseAction => CanResume ? ButtonAction.Resume : ButtonAction.Pause;
    public string PauseHint => PauseState switch
    {
        RunPauseState.Pausing => "Continue without pausing at the next safe point.",
        RunPauseState.Paused => "Continue this run from where it paused.",
        _ => "Pause at the next safe point. The current item may finish first."
    };
    public string? PauseMessage => PauseState switch
    {
        RunPauseState.Pausing => "Pausing at the next safe point…",
        RunPauseState.Paused => "Processing paused.",
        _ => null
    };

    partial void OnPauseStateChanged(RunPauseState oldValue, RunPauseState newValue)
    {
        if (oldValue != RunPauseState.Paused && newValue != RunPauseState.Paused) return;
        OnPropertyChanged(nameof(IsPaused));
        if (IsIndeterminate) OnPropertyChanged(nameof(ShowPreparation));
    }

    internal ProcessingRun Begin(string title, string source, bool isIndeterminate = false)
    {
        if (activeRun != null) throw new InvalidOperationException("A processing run is already active.");
        var run = new ProcessingRun(Report, ActivityLog.SetElapsed, updateEstimate: ActivityLog.UpdateEstimate);
        activeRun = run;
        try
        {
            Title = title;
            Source = source;
            ActivityLog.Reset(source);
            ActivityLog.UpdateItemCount(0, completed: null);
            ActivityLog.SetElapsed("00:00:00");
            ItemPercent = TotalPercent = 0;
            IsIndeterminate = isIndeterminate;
            CancelRequested = false;
            PauseState = RunPauseState.Running;
            OnPropertyChanged(nameof(IsActive));
            StopCommand.NotifyCanExecuteChanged();
            return run;
        }
        catch
        {
            End(run);
            throw;
        }
    }

    internal void Report(ConversionProgress report)
    {
        bool preparationFinished = IsIndeterminate && !report.IsIndeterminate;
        IsIndeterminate = report.IsIndeterminate;
        ItemPercent = report.FilePercent;
        TotalPercent = report.TotalPercent;
        if (ActivityLog.ProgressMessage(report) is { } message)
        {
            if (!CancelRequested) setStatus(message);
            ActivityLog.AddProgress(message);
        }
        else if (preparationFinished && !CancelRequested) setStatus(report.Message);
    }

    internal void MarkComplete() => ItemPercent = TotalPercent = 100;

    private bool CanStop => IsActive && !CancelRequested;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        if (CancelRequested || activeRun is not { } run) return;
        CancelRequested = true;
        PauseState = RunPauseState.Inactive;
        setStatus("Stopping at the next safe point. Completed changes are kept.");
        run.Cancel();
    }

    internal void End(ProcessingRun? run)
    {
        if (run == null || run != activeRun) return;
        run.Dispose();
        ActivityLog.SetElapsed(run.Elapsed);
        activeRun = null;
        IsIndeterminate = false;
        PauseState = RunPauseState.Inactive;
        OnPropertyChanged(nameof(IsActive));
        StopCommand.NotifyCanExecuteChanged();
    }

    // Allow a second click to withdraw a pending pause during a long encode.
    [RelayCommand(CanExecute = nameof(ShowPauseButton), AllowConcurrentExecutions = true)]
    private async Task TogglePauseAsync()
    {
        if (!ShowPauseButton || activeRun is not { } run) return;
        if (CanResume)
        {
            run.Resume();
            PauseState = RunPauseState.Running;
            return;
        }

        var request = run.PauseAsync();
        PauseState = RunPauseState.Pausing;
        if (await request && activeRun == run && PauseState == RunPauseState.Pausing)
        {
            ActivityLog.SetElapsed(run.Elapsed);
            PauseState = RunPauseState.Paused;
        }
    }
}
