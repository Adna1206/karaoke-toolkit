using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Data.Converters;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KaraokeToolkit.App.Shared;
using KaraokeToolkit.App.Shared.Previews;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.FileOperations.AlphabeticalGrouping;

namespace KaraokeToolkit.App.Features.AlphabeticalGrouping;

internal sealed record AlphabeticalGroupingSubmission(AlphabeticalOrganizeScope Scope, bool IgnoreLeadingThe,
    string? TrackIdSeparator, AlphabeticalGroupingPlan Plan);

public sealed record AlphabeticalPreviewIssue(AlphabeticalGroupingItem Item)
{
    public string SourceName => Path.GetFileName(Item.Source);
}

public sealed partial class AlphabeticalGroupingViewModel(IReadOnlyList<string> inputs, bool ignoreLeadingThe,
    AlphabeticalOrganizer organizer) : DestinationPreviewViewModel
{
    private const string DefaultTrackIdSeparator = " - ";
    private readonly bool initialIgnoreLeadingThe = ignoreLeadingThe;
    private readonly PreviewWork<AlphabeticalOrganizer.InputSnapshot> work = new();
    private AlphabeticalGroupingSubmission? preview;

    public PreviewProgress PreviewProgress { get; } = new();
    public IReadOnlyList<string> TrackIdSeparators { get; } = [DefaultTrackIdSeparator, ". ", " – ", "_", " "];
    public static FuncValueConverter<string, string> TrackIdSeparatorLabel { get; } = new(separator =>
        separator == " " ? "Whitespace (spaces or tabs)" : $"“{separator}”");

    [ObservableProperty, NotifyPropertyChangedFor(nameof(OrganizeFiles), nameof(ShowTrackIdSeparator), nameof(CanApply))]
    public partial int ScopeIndex { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply))]
    public partial bool IgnoreLeadingThe { get; set; } = ignoreLeadingThe;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowTrackIdSeparator))]
    public partial bool SkipLeadingTrackId { get; set; }
    [ObservableProperty]
    public partial string? TrackIdSeparator { get; set; } = DefaultTrackIdSeparator;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply), nameof(CanPreview))]
    public partial bool IsBusy { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasIssues))]
    public partial IReadOnlyList<AlphabeticalPreviewIssue> Issues { get; private set; } = [];
    [ObservableProperty]
    public partial string Status { get; private set; } = "Refresh to review the destination paths.";
    [ObservableProperty]
    public partial StatusKind StatusSeverity { get; private set; }

    public bool OrganizeFiles => ScopeIndex == (int)AlphabeticalOrganizeScope.Files;
    public bool ShowTrackIdSeparator => OrganizeFiles && SkipLeadingTrackId;
    public bool HasIssues => Issues.Count > 0;
    public bool CanPreview => !IsBusy;
    public override bool CanApply => !IsBusy && preview != null && Selection.SelectedCount > 0;
    internal bool HasEdits => !OrganizeFiles || IgnoreLeadingThe != initialIgnoreLeadingThe || SkipLeadingTrackId || Selection.HasExclusions;
    internal Task PendingPreview { get; private set; } = Task.CompletedTask;

    partial void OnScopeIndexChanged(int value) => UpdatePreview();
    partial void OnIgnoreLeadingTheChanged(bool value) => UpdatePreview();
    partial void OnSkipLeadingTrackIdChanged(bool value) => UpdatePreview();
    partial void OnTrackIdSeparatorChanged(string? value)
    {
        if (ShowTrackIdSeparator) UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (work.CanUpdate) PendingPreview = UpdatePreviewAsync(refresh: false, CancellationToken.None);
    }

    [RelayCommand]
    internal Task RefreshAsync(CancellationToken token = default) => UpdatePreviewAsync(refresh: true, token);

    internal void StopPreview()
    {
        work.Stop();
        PreviewProgress.Finish();
    }

    private async Task UpdatePreviewAsync(bool refresh, CancellationToken token)
    {
        using var requestWork = work.Begin(refresh, token);
        if (requestWork == null) return;
        var cancellation = requestWork.Token;
        var scope = (AlphabeticalOrganizeScope)ScopeIndex;
        bool ignoreArticle = IgnoreLeadingThe;
        string? separator = ShowTrackIdSeparator ? TrackIdSeparator ?? "" : null;
        preview = null;
        IsBusy = true;
        Status = "Updating preview…";
        StatusSeverity = StatusKind.Info;
        PreviewProgress.Begin(status => Status = status);
        try
        {
            if (!refresh) await Task.Delay(PreviewWork<AlphabeticalOrganizer.InputSnapshot>.EditDelay, cancellation);
            var scan = work.ReadAsync(PreviewProgress, (scanToken, loading) => organizer.ReadInputsAsync(inputs, scanToken, loading.Folder), cancellation);
            if (!scan.IsCompleted) Status = "Finding items to group…";
            var snapshot = await scan;
            cancellation.ThrowIfCancellationRequested();
            var targets = PreviewProgress.StartRows();
            Status = "Checking destinations…";
            var result = await Task.Run(() =>
            {
                var plan = snapshot.Plan(scope, ignoreArticle, separator, cancellation, targets.Add);
                var moves = new List<DestinationPreviewItem>();
                var issues = new List<AlphabeticalPreviewIssue>();
                foreach (var item in plan.Items)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (item.CanApply)
                        moves.Add(new(item.Source, item.Destination, Path.GetDirectoryName(item.Source)!,
                            scope == AlphabeticalOrganizeScope.Folders, AlphabeticalOrganizer.ApprovalGroup(item.Source, scope)));
                    else
                        issues.Add(new(item));
                }
                return (plan, moves, issues, tree: DestinationPreview.Build(moves, cancellation, groupSiblingRoots: true));
            }, cancellation);
            cancellation.ThrowIfCancellationRequested();
            preview = new(scope, ignoreArticle, separator, result.plan);
            SetTree(result.tree, result.moves.Select(item => item.ApprovalKey));
            Issues = result.issues;
            Status = $"{result.moves.Count} ready · {Issues.Count} skipped";
            StatusSeverity = result.moves.Count == 0 || HasIssues ? StatusKind.Warning : StatusKind.Success;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            if (!cancellation.IsCancellationRequested)
            {
                SetTree([], []);
                Issues = [];
                Status = error.Message;
                StatusSeverity = StatusKind.Failure;
            }
        }
        finally
        {
            if (work.Finish(requestWork))
            {
                if (cancellation.IsCancellationRequested) Status = "Preview cancelled.";
                PreviewProgress.Finish();
                IsBusy = false;
            }
        }
    }

    internal AlphabeticalGroupingSubmission? BuildSubmission()
    {
        if (!CanApply || preview is not { } approved) return null;
        var items = approved.Plan.Items.Where(item => !item.CanApply ||
            Selection.Includes(AlphabeticalOrganizer.ApprovalGroup(item.Source, approved.Scope))).ToArray();
        return approved with { Plan = approved.Plan with { Items = items } };
    }
}
