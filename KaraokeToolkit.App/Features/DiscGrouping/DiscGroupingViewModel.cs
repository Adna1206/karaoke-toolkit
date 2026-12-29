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
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.FileOperations.DiscGrouping;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;
using KaraokeToolkit.Core.Naming;

namespace KaraokeToolkit.App.Features.DiscGrouping;

internal sealed record DiscGroupingSubmission(DiscGroupingRequest Request, DiscGroupingPlan Plan);

public sealed record DiscGroupingIssue(FilenameRenameItem Item)
{
    public string SourceName => Path.GetFileName(Item.Source);
}

public sealed partial class DiscGroupingViewModel(IReadOnlyList<string> inputs, bool recurse) : DestinationPreviewViewModel
{
    private const string Automatic = "Automatic";
    private readonly bool initialRecurse = recurse;
    private readonly PreviewWork<FilenameRenameService.InputSnapshot> work = new();
    private DiscGroupingSubmission? preview;

    public PreviewProgress PreviewProgress { get; } = new();
    public IReadOnlyList<string> Patterns { get; } = [Automatic,
        .. KaraokeFilenamePattern.Presets.Where(pattern => pattern.Contains("%DISC%", StringComparison.Ordinal))];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanUppercaseDisc))]
    public partial bool NormalizeFolders { get; set; } = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanUppercaseDisc))]
    public partial bool NormalizeFiles { get; set; }
    [ObservableProperty] public partial bool RenameZipMembers { get; set; } = true;
    [ObservableProperty] public partial bool UppercaseDisc { get; set; }
    [ObservableProperty] public partial bool IncludeSubfolders { get; set; } = recurse;
    [ObservableProperty] public partial string? FilenamePattern { get; set; } = Automatic;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply), nameof(CanPreview))]
    public partial bool IsBusy { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasIssues))]
    public partial IReadOnlyList<DiscGroupingIssue> Issues { get; private set; } = [];
    [ObservableProperty] public partial string Status { get; private set; } = "Refresh to review the destination paths.";
    [ObservableProperty] public partial StatusKind StatusSeverity { get; private set; }

    public bool HasIssues => Issues.Count > 0;
    public bool CanPreview => !IsBusy;
    public bool CanUppercaseDisc => NormalizeFolders || NormalizeFiles;
    public override bool CanApply => !IsBusy && preview != null && Selection.SelectedCount > 0;
    internal bool HasEdits => !NormalizeFolders || NormalizeFiles || !RenameZipMembers || UppercaseDisc || IncludeSubfolders != initialRecurse ||
        FilenamePattern != Automatic || Selection.HasExclusions;
    internal Task PendingPreview { get; private set; } = Task.CompletedTask;

    partial void OnNormalizeFoldersChanged(bool value) => UpdatePreview();
    partial void OnNormalizeFilesChanged(bool value) => UpdatePreview();
    partial void OnRenameZipMembersChanged(bool value) => UpdatePreview();
    partial void OnUppercaseDiscChanged(bool value) => UpdatePreview();
    partial void OnIncludeSubfoldersChanged(bool value) => UpdatePreview();
    partial void OnFilenamePatternChanged(string? value) => UpdatePreview();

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
        var request = new DiscGroupingRequest(inputs, IncludeSubfolders, NormalizeFolders, NormalizeFiles,
            FilenamePattern == Automatic ? null : FilenamePattern ?? "", UppercaseDisc, RenameZipMembers);
        preview = null;
        IsBusy = true;
        Status = "Updating preview…";
        StatusSeverity = StatusKind.Info;
        PreviewProgress.Begin(status => Status = status);
        try
        {
            if (!refresh) await Task.Delay(PreviewWork<FilenameRenameService.InputSnapshot>.EditDelay, cancellation);
            var scan = work.ReadAsync(PreviewProgress, (scanToken, loading) => Task.Run(() => FilenameRenameService.ReadInputs(inputs, scanToken, loading.Folder), scanToken), cancellation);
            if (!scan.IsCompleted) Status = "Finding tracks to group…";
            var snapshot = await scan;
            cancellation.ThrowIfCancellationRequested();
            Status = "Checking Disc ID folders…";
            var proposals = PreviewProgress.StartRows();
            var result = await Task.Run(() => BuildPreview(request, snapshot, proposals, cancellation), cancellation);
            cancellation.ThrowIfCancellationRequested();
            preview = new(request, result.Plan);
            SetTree(result.Tree, result.Keys);
            Issues = result.Issues;
            Status = $"{result.Ready} ready · {Issues.Count} skipped";
            StatusSeverity = result.Ready == 0 || HasIssues ? StatusKind.Warning : StatusKind.Success;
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

    private static (DiscGroupingPlan Plan, IReadOnlyList<DestinationPreviewNode> Tree, string[] Keys,
        List<DiscGroupingIssue> Issues, int Ready) BuildPreview(DiscGroupingRequest request,
        FilenameRenameService.InputSnapshot snapshot, PreviewRows proposals, CancellationToken token)
    {
        var plan = DiscGroupingService.Plan(request, snapshot, token, item =>
            proposals.Add(item.Source, item.Issue ?? $"Proposed: {item.Destination}"));
        var moves = new List<DestinationPreviewItem>();
        var issues = new List<DiscGroupingIssue>();
        foreach (var item in plan.Items)
        {
            token.ThrowIfCancellationRequested();
            if (item.Destination is not { } target)
            {
                issues.Add(new(item));
                continue;
            }
            string zipChanges = string.Join("\n", item.ZipMembers.Where(member => member.Source != member.Destination)
                .Select(member => $"{member.Source} → {member.Destination}"));
            moves.Add(new(item.Source, target, Path.GetDirectoryName(item.Source)!, false,
                KaraokeCompanions.ApprovalGroup(item.Source), zipChanges.Length == 0 ? null : zipChanges));
        }
        var tree = DestinationPreview.Build(moves, token, groupSiblingRoots: true);
        return (plan, tree, moves.Select(move => move.ApprovalKey).ToArray(), issues, moves.Count);
    }

    internal DiscGroupingSubmission? BuildSubmission() => CanApply && preview is { } approved
        ? approved with { Plan = new(approved.Plan.Items.Where(item => item.Destination == null ||
            Selection.Includes(KaraokeCompanions.ApprovalGroup(item.Source))).ToArray()) }
        : null;
}
