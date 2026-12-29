using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KaraokeToolkit.App.Shared;
using KaraokeToolkit.App.Shared.Previews;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.FileOperations.Flattening;

namespace KaraokeToolkit.App.Features.Flattening;

internal sealed record FlattenSubmission(FlattenPlan Plan, IReadOnlySet<string> SelectedGroups);

public sealed partial class FlattenViewModel : DestinationPreviewViewModel
{
    private readonly IReadOnlyList<string> inputs;
    private readonly FolderFlatteningService service;
    private readonly PreviewWork<FlattenPlan> work = new();
    private FlattenPlan? plan;

    public FlattenViewModel(IReadOnlyList<string> inputs, FolderFlatteningService service)
    {
        this.inputs = inputs;
        this.service = service;
        Selection.Changed += UpdateCleanup;
    }

    [ObservableProperty] public partial decimal? Levels { get; set; } = 1;
    [ObservableProperty] public partial bool AllLevels { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply), nameof(CanPreview))]
    public partial bool IsBusy { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDetails))]
    public partial IReadOnlyList<ConversionFileResult> Issues { get; private set; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDetails), nameof(CanApply))]
    public partial IReadOnlyList<string> FoldersToRemove { get; private set; } = [];
    [ObservableProperty] public partial string Status { get; private set; } = "Preparing preview…";
    [ObservableProperty] public partial StatusKind StatusSeverity { get; private set; }

    public PreviewProgress PreviewProgress { get; } = new();
    public bool HasDetails => FoldersToRemove.Count > 0 || Issues.Count > 0;
    public bool CanPreview => !IsBusy;
    public override bool CanApply => !IsBusy && plan != null && (Selection.SelectedCount > 0 || FoldersToRemove.Count > 0);
    internal bool HasEdits => Levels != 1 || AllLevels || Selection.HasExclusions;
    internal Task PendingPreview { get; private set; } = Task.CompletedTask;

    partial void OnLevelsChanged(decimal? value)
    {
        if (!AllLevels) UpdatePreview();
    }

    partial void OnAllLevelsChanged(bool value) => UpdatePreview();

    private void UpdatePreview()
    {
        if (work.CanUpdate) PendingPreview = PreviewAsync(refresh: false, CancellationToken.None);
    }

    [RelayCommand]
    internal Task RefreshAsync(CancellationToken token = default) => PreviewAsync(refresh: true, token);

    internal void StopPreview()
    {
        work.Stop();
        PreviewProgress.Finish();
    }

    private async Task PreviewAsync(bool refresh, CancellationToken token)
    {
        using var request = work.Begin(refresh, token);
        if (request == null) return;
        var cancellation = request.Token;
        var levels = Levels;
        bool allLevels = AllLevels;
        plan = null;
        IsBusy = true;
        Status = "Finding items to flatten…";
        StatusSeverity = StatusKind.Info;
        PreviewProgress.Begin(status => Status = status);
        try
        {
            if (!refresh) await Task.Delay(PreviewWork<FlattenPlan>.EditDelay, cancellation);
            int? depth = null;
            if (!allLevels)
            {
                if (levels is not decimal number || number < 1 || number > int.MaxValue || number != decimal.Truncate(number))
                    throw new ArgumentException("Enter a whole number of levels greater than zero.");
                depth = (int)number;
            }
            var result = await service.PlanAsync(inputs, depth, cancellation, PreviewProgress.StartRows().Folder);
            var tree = await Task.Run(() => DestinationPreview.Build(result.Moves.Select(move => new DestinationPreviewItem(
                move.Source, move.Destination, move.Root, move.IsDirectory, move.Group)), cancellation, groupBySource: true), cancellation);
            cancellation.ThrowIfCancellationRequested();
            plan = result;
            Issues = result.Issues;
            SetTree(tree, result.Moves.Select(move => move.Group));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (!cancellation.IsCancellationRequested)
            {
                SetTree([], []);
                Issues = [];
                FoldersToRemove = [];
                StatusSeverity = StatusKind.Failure;
                Status = error.Message;
            }
        }
        finally
        {
            if (work.Finish(request))
            {
                if (cancellation.IsCancellationRequested) Status = "Preview cancelled.";
                PreviewProgress.Finish();
                IsBusy = false;
            }
        }
    }

    private IReadOnlySet<string> SelectedGroups(FlattenPlan preview) =>
        preview.Moves.Select(move => move.Group).Where(Selection.Includes)
            .ToHashSet(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private void UpdateCleanup()
    {
        if (plan is not { } preview) return;
        FoldersToRemove = preview.FoldersToRemove(SelectedGroups(preview));
        Status = $"{preview.Moves.Count} ready · {FoldersToRemove.Count} folders to remove · {Issues.Count} skipped";
        StatusSeverity = Issues.Count > 0 || Selection.SelectedCount == 0 && FoldersToRemove.Count == 0 ? StatusKind.Warning : StatusKind.Success;
    }

    internal FlattenSubmission? BuildSubmission() => CanApply && plan is { } approved ? new(approved, SelectedGroups(approved)) : null;
}
