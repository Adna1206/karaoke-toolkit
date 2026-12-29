using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KaraokeToolkit.App.Shared;
using KaraokeToolkit.App.Shared.Previews;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.Naming;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;

namespace KaraokeToolkit.App.Features.FilenameRename;

internal sealed record FilenameRenameSubmission(FilenameRenameRequest Request, FilenameRenamePlan Plan);

public sealed record FilenameRenamePreviewRow(FilenameRenameItem Item)
{
    public PreviewChoice? Approval { get; init; }
    public string SourceName => Path.GetFileName(Item.Source);
    public string? DestinationName => Path.GetFileName(Item.Destination);
    public NameChange Highlight { get; } = NameChange.Compare(Path.GetFileName(Item.Source), Path.GetFileName(Item.Destination) ?? "");
    public bool HasZipChanges => Item.ZipMembers.Any(member => member.Source != member.Destination);
    public string CurrentZipNames => string.Join('\n', Item.ZipMembers.Where(member => member.Source != member.Destination).Select(member => member.Source));
    public string NewZipNames => string.Join('\n', Item.ZipMembers.Where(member => member.Source != member.Destination).Select(member => member.Destination));
    public override string ToString() => Item.Destination == null
        ? $"{SourceName}. {Item.Issue}"
        : $"{SourceName} to {DestinationName}";
}

public sealed record NameChange(string Prefix, string Changed, string Suffix)
{
    internal static NameChange Compare(string before, string after)
    {
        int limit = Math.Min(before.Length, after.Length);
        int start = 0, end = 0;
        while (start < limit && before[start] == after[start]) start++;
        while (end < limit - start && before[^(end + 1)] == after[^(end + 1)]) end++;
        if (start > 0 && char.IsHighSurrogate(after[start - 1])) start--;
        if (end > 0 && char.IsLowSurrogate(after[^end])) end--;
        return new(after[..start], after[start..^end], after[^end..]);
    }
}

public sealed partial class FilenameRenameViewModel(IReadOnlyList<string> inputs, bool recurse,
    IReadOnlyList<string> patterns, bool trackIdSeparator = false, FilenameCleanupOptions? cleanup = null) : SelectablePreviewViewModel
{
    private const string DefaultPattern = KaraokeFilenamePattern.DiscIdTrackArtistTitle;
    private const string DiscTrackTitleArtist = "%DISC%-%TRACK% %TITLE% - %ARTIST%";
    private readonly bool initialRecurse = recurse;
    private readonly PreviewWork<FilenameRenameService.InputSnapshot> work = new();
    private FilenameRenameSubmission? preview;

    public IReadOnlyList<string> SourcePatterns { get; } = patterns.Append(DiscTrackTitleArtist).Distinct(StringComparer.Ordinal).ToArray();
    public IReadOnlyList<string> DestinationPatterns { get; } = patterns;
    public PreviewProgress PreviewProgress { get; } = new();
    public bool IsTrackIdSeparator => trackIdSeparator;
    private CleanupSettingsViewModel? settings;
    public CleanupSettingsViewModel Cleanup
    {
        get
        {
            if (settings != null) return settings;
            settings = new(cleanup ?? new());
            settings.PropertyChanged += (_, _) => UpdatePreview();
            return settings;
        }
    }
    public bool IsCleanup => cleanup != null;
    public bool IsPattern => !IsCleanup && !IsTrackIdSeparator;
    public ButtonAction ApplyAction => IsCleanup ? ButtonAction.Cleanup : ButtonAction.Rename;
    public string Title => IsCleanup ? "Clean Up Filenames" : IsTrackIdSeparator ? "Change Track ID Separator" : "Rename by Filename Pattern";

    [ObservableProperty]
    public partial int SeparatorModeIndex { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply))]
    public partial string SourcePattern { get; set; } = DefaultPattern;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply))]
    public partial string DestinationPattern { get; set; } = DefaultPattern;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply))]
    public partial bool RemoveDiscWhitespace { get; set; } = FilenameRenameRequest.DefaultRemoveDiscWhitespace;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply))]
    public partial bool UppercaseDisc { get; set; } = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply))]
    public partial bool IncludeSubfolders { get; set; } = recurse;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply))]
    public partial bool RenameZipMembers { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply), nameof(CanPreview))]
    public partial bool IsBusy { get; private set; }
    [ObservableProperty]
    public partial IReadOnlyList<FilenameRenamePreviewRow> Changes { get; private set; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasIssues))]
    public partial IReadOnlyList<FilenameRenamePreviewRow> Issues { get; private set; } = [];
    [ObservableProperty]
    public partial string Status { get; private set; } = "Preparing preview…";
    [ObservableProperty]
    public partial StatusKind StatusSeverity { get; private set; }

    public bool CanPreview => !IsBusy;
    public bool HasIssues => Issues.Count > 0;
    public override bool CanApply => !IsBusy && preview?.Request == Request && Selection.SelectedCount > 0;
    internal bool HasEdits => IsCleanup && Cleanup.Options != cleanup || SourcePattern != DefaultPattern || DestinationPattern != DefaultPattern ||
        RemoveDiscWhitespace != FilenameRenameRequest.DefaultRemoveDiscWhitespace || !UppercaseDisc || IncludeSubfolders != initialRecurse ||
        RenameZipMembers || SeparatorModeIndex != 0 || Selection.HasExclusions;
    private FilenameRenameRequest Request => IsCleanup ? Cleanup.Options.ForInputs(inputs, IncludeSubfolders) :
        new(inputs, SourcePattern, DestinationPattern, RemoveDiscWhitespace, IncludeSubfolders, UppercaseDisc,
            RenameZipMembers, IsTrackIdSeparator ? (TrackIdSeparatorMode)SeparatorModeIndex : null);
    internal Task PendingPreview { get; private set; } = Task.CompletedTask;

    partial void OnSourcePatternChanged(string value) => UpdatePreview();
    partial void OnDestinationPatternChanged(string value) => UpdatePreview();
    partial void OnRemoveDiscWhitespaceChanged(bool value) => UpdatePreview();
    partial void OnUppercaseDiscChanged(bool value) => UpdatePreview();
    partial void OnIncludeSubfoldersChanged(bool value) => UpdatePreview();
    partial void OnRenameZipMembersChanged(bool value) => UpdatePreview();
    partial void OnSeparatorModeIndexChanged(int value) => UpdatePreview();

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
        var request = Request;
        preview = null;
        IsBusy = true;
        Status = "Updating preview…";
        StatusSeverity = StatusKind.Info;
        PreviewProgress.Begin(status => Status = status);
        try
        {
            if (!refresh) await Task.Delay(PreviewWork<FilenameRenameService.InputSnapshot>.EditDelay, cancellation);
            var scan = work.ReadAsync(PreviewProgress, (scanToken, loading) => Task.Run(() => FilenameRenameService.ReadInputs(inputs, scanToken, loading.Folder), scanToken), cancellation);
            if (!scan.IsCompleted) Status = "Scanning inputs…";
            var snapshot = await scan;
            cancellation.ThrowIfCancellationRequested();
            Status = "Planning filenames…";
            var proposals = PreviewProgress.StartRows();
            var result = await Task.Run(() =>
            {
                var plan = FilenameRenameService.Plan(request, snapshot, cancellation, item =>
                    proposals.Add(item.Source, item.Issue ?? $"Proposed: {Path.GetFileName(item.Destination)}"));
                var changes = new List<FilenameRenamePreviewRow>();
                var skipped = new List<FilenameRenamePreviewRow>();
                foreach (var item in plan.Items)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var row = new FilenameRenamePreviewRow(item);
                    if (item.Destination == null) skipped.Add(row);
                    else changes.Add(row);
                }
                return (plan, changes, skipped);
            }, cancellation);
            cancellation.ThrowIfCancellationRequested();
            preview = new(request, result.plan);
            Selection.SetChoices(result.changes.Select(row => KaraokeCompanions.ApprovalGroup(row.Item.Source)));
            Changes = result.changes.Select(row => row with { Approval = Selection.Choice(KaraokeCompanions.ApprovalGroup(row.Item.Source)) }).ToArray();
            Issues = IsCleanup ? result.skipped.OrderBy(row => row.Item.IsUnchanged).ToArray() : result.skipped;
            int unchanged = IsCleanup ? Issues.Count(row => row.Item.IsUnchanged) : 0;
            int skipped = Issues.Count - unchanged;
            Status = $"{Changes.Count} ready · {skipped} skipped" + (unchanged > 0 ? $" · {unchanged} unchanged" : "");
            StatusSeverity = Changes.Count == 0 || skipped > 0 ? StatusKind.Warning : StatusKind.Success;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or FormatException)
        {
            if (!cancellation.IsCancellationRequested)
            {
                Changes = [];
                Issues = [];
                Selection.SetChoices([]);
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

    internal FilenameRenameSubmission? BuildSubmission() => CanApply && preview is { } approved
        ? approved with { Plan = new(approved.Plan.Items.Where(item => item.Destination == null ||
            Selection.Includes(KaraokeCompanions.ApprovalGroup(item.Source))).ToArray()) }
        : null;
}
