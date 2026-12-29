using KaraokeToolkit.Core.Recovery;
using CommunityToolkit.Mvvm.ComponentModel;
using KaraokeToolkit.App.Shared;
using KaraokeToolkit.App.Shared.Previews;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.FileOperations;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KaraokeToolkit.Core.FileOperations.TrackGrouping;

namespace KaraokeToolkit.App.Features.TrackGrouping;

internal sealed record TrackGroupingSubmission(OperationRequest Request, TrackGroupingPlan Plan);
public sealed record TrackGroupingPreviewIssue(string Source, string Reason)
{
    public string SourceName => Path.GetFileName(Path.TrimEndingDirectorySeparator(Source));
}
public sealed partial class TrackGroupingViewModel(IReadOnlyList<string> inputs) : DestinationPreviewViewModel
{
    private readonly PreviewWork<TrackGroupingPlanner.InputScan> work = new();
    private TrackGroupingSubmission? submission;
    private bool destinationSelected;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(NeedsWholeFolderDestination))]
    public partial string? OutputFolder { get; set; } = DefaultOutput(inputs, wholeFolders: false);
    private readonly string? defaultFileOutput = DefaultOutput(inputs, wholeFolders: false);
    private readonly string? defaultFolderOutput = DefaultOutput(inputs, wholeFolders: true);
    private readonly bool multipleSelectedFolders = inputs.Count > 1 && inputs.All(Directory.Exists);
    private string? wholeFolderDestination;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ScanFolders), nameof(UsesSelectedFolderRoots), nameof(NeedsWholeFolderDestination))]
    public partial int FolderHandling { get; set; }
    [ObservableProperty] public partial bool Recurse { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UsesTrailingDigits)), NotifyPropertyChangedFor(nameof(UsesRanges))]
    public partial int GroupingMode { get; set; }
    [ObservableProperty] public partial decimal? TrailingDigits { get; set; } = 2;
    [ObservableProperty] public partial int MaskStyle { get; set; }
    [ObservableProperty] public partial bool CreateParents { get; set; }
    [ObservableProperty] public partial decimal? MaxParentLevels { get; set; } = 0;
    [ObservableProperty] public partial bool SkipSingleChildParents { get; set; } = true;
    [ObservableProperty] public partial decimal? RangeSize { get; set; } = 50;
    [ObservableProperty] public partial decimal? RangeStart { get; set; } = 1;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UsesCustomRangeSeparator))]
    public partial int RangeSeparatorStyle { get; set; }
    [ObservableProperty] public partial string? CustomRangeSeparator { get; set; } = " - ";
    [ObservableProperty] public partial int IdSeparatorStyle { get; set; }
    [ObservableProperty] public partial decimal? MinimumIdDigits { get; set; } = 0;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ApplyAction))]
    public partial bool Move { get; set; } = true;
    [ObservableProperty] public partial StatusKind StatusSeverity { get; set; }
    [ObservableProperty] public partial string Status { get; set; } = "";
    public PreviewProgress PreviewProgress { get; } = new();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasIssues))]
    public partial IReadOnlyList<TrackGroupingPreviewIssue> Issues { get; set; } = [];

    partial void OnFolderHandlingChanged(int oldValue, int newValue)
    {
        if (multipleSelectedFolders)
        {
            OutputFolder = newValue == 1 ? wholeFolderDestination ?? defaultFolderOutput : null;
            return;
        }
        if (!destinationSelected && OutputFolder == (oldValue == 1 ? defaultFolderOutput : defaultFileOutput))
            OutputFolder = (newValue == 1 ? defaultFolderOutput : defaultFileOutput) ?? OutputFolder;
    }

    internal void SetSelectedDestination(string destination)
    {
        if (multipleSelectedFolders && FolderHandling == 1) wholeFolderDestination = destination;
        destinationSelected = true;
        OutputFolder = destination;
    }

    private static string? DefaultOutput(IReadOnlyList<string> paths, bool wholeFolders)
    {
        var folders = paths.Select(path =>
        {
            string fullPath = Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(path));
            return !wholeFolders && Directory.Exists(fullPath) ? fullPath : Path.GetDirectoryName(fullPath);
        }).Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .Take(2).ToArray();
        return folders.Length == 1 ? folders[0] : null;
    }

    public bool ScanFolders => FolderHandling == 0;
    public bool UsesSelectedFolderRoots => multipleSelectedFolders && ScanFolders;
    public bool NeedsWholeFolderDestination => multipleSelectedFolders && !ScanFolders && OutputFolder == null;
    public bool UsesTrailingDigits => GroupingMode == 0;
    public bool UsesRanges => GroupingMode == 1;
    public bool UsesCustomRangeSeparator => RangeSeparatorStyle == 2;
    public ButtonAction ApplyAction => Move ? ButtonAction.MoveItems : ButtonAction.CopyItems;
    public bool HasIssues => Issues.Count > 0;
    public override bool CanApply => submission != null && Selection.SelectedCount > 0;
    private bool hasEdits;
    internal bool HasEdits => hasEdits || Selection.HasExclusions;
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(OutputFolder) or nameof(FolderHandling) or nameof(Recurse) or
            nameof(GroupingMode) or nameof(TrailingDigits) or nameof(MaskStyle) or nameof(CreateParents) or
            nameof(MaxParentLevels) or nameof(SkipSingleChildParents) or nameof(RangeSize) or nameof(RangeStart) or
            nameof(RangeSeparatorStyle) or nameof(CustomRangeSeparator) or nameof(IdSeparatorStyle) or nameof(MinimumIdDigits) or nameof(Move))
        {
            if (e.PropertyName != nameof(OutputFolder) || work.HasStarted) hasEdits = true;
            if (work.CanUpdate) _ = PreviewAsync(debounce: true);
        }
    }

    internal TrackGroupingSubmission? GetSubmission() => CanApply && submission is { } approved
        ? approved with { Plan = approved.Plan with
        {
            Items = approved.Plan.Items.Where(item => Selection.Includes(TrackGroupingPlanner.ApprovalGroup(item))).ToArray()
        } } : null;

    internal void StopPreview()
    {
        work.Stop();
        PreviewProgress.Finish();
    }

    internal async Task PreviewAsync(bool refresh = false, bool debounce = false)
    {
        using var requestWork = work.Begin(refresh, CancellationToken.None);
        if (requestWork == null) return;
        var token = requestWork.Token;
        submission = null;
        OnPropertyChanged(nameof(CanApply));
        StatusSeverity = StatusKind.Info;
        Status = "Updating preview…";
        var report = PreviewProgress.Begin(status => Status = status);
        try
        {
            if (debounce) await Task.Delay(PreviewWork<TrackGroupingPlanner.InputScan>.EditDelay, token);
            bool hasDestination = !string.IsNullOrWhiteSpace(OutputFolder);
            if (hasDestination && !Path.IsPathFullyQualified(OutputFolder!))
                throw new ArgumentException("Enter a full destination folder path.");
            // A hypothetical destination lets the planner build the tree before the user picks a folder.
            string destination = hasDestination ? OutputFolder! : Path.Combine(Path.GetTempPath(), "Karaoke Toolkit Preview " + Guid.NewGuid());
            var options = BuildOptions();
            var request = new OperationRequest(OperationId.GroupByTrackId, inputs) { OutputFolder = OutputFolder ?? "", Grouping = options };
            var scan = work.ReadAsync(PreviewProgress, (scanToken, loading) => Task.Run(() => TrackGroupingPlanner.InputScan.Read(inputs,
                hasDestination ? destination : null, scanToken, loading.Folder), scanToken), token);
            if (!scan.IsCompleted) report("Scanning inputs", 0, 0);
            var sources = await scan;
            token.ThrowIfCancellationRequested();
            var targets = PreviewProgress.StartRows();
            bool checkedDestination = options.UseSelectedFolderRoots || hasDestination && sources.CanCheckDestination(destination);
            bool needsDestination = !options.UseSelectedFolderRoots && !hasDestination;
            var preview = await Task.Run(() =>
            {
                var plan = TrackGroupingPlanner.Plan(sources, destination, needsDestination ? options with { Move = false } : options,
                    token, (stage, completed, total) => report(stage switch
                    {
                        TrackGroupingPlanningStage.Grouping => "Grouping items",
                        TrackGroupingPlanningStage.BuildingGroups => "Building group folders",
                        TrackGroupingPlanningStage.CheckingDestinations => "Checking item destinations",
                        TrackGroupingPlanningStage.CheckingConflicts => "Checking grouping conflicts",
                        _ => "Preparing preview"
                    }, completed, total), skipOccupiedGroups: true,
                    onTarget: (source, target) => targets.Add(source, $"Proposed: {target}"));
                report("Preparing preview", 0, 0);
                var tree = DestinationPreview.Build(plan.Items.Select(item => new DestinationPreviewItem(item.Source,
                    item.Destination, item.DestinationRoot ?? destination, item.IsDirectory, TrackGroupingPlanner.ApprovalGroup(item))),
                    token, groupSiblingRoots: options.UseSelectedFolderRoots);
                var issues = plan.Issues.Select(issue => new TrackGroupingPreviewIssue(issue.Source,
                    $"{(issue.IsConflict ? "Conflict" : "Skipped")} · {issue.Message}")).ToArray();
                return (plan, tree, issues, conflict: plan.Issues.Any(issue => issue.IsConflict));
            }, token);
            token.ThrowIfCancellationRequested();

            SetTree(preview.tree, preview.plan.Items.Select(TrackGroupingPlanner.ApprovalGroup));
            Issues = preview.issues;
            bool conflict = preview.conflict;
            if (checkedDestination && preview.plan.Items.Count > 0 && !conflict)
                submission = new(request, preview.plan);
            OnPropertyChanged(nameof(CanApply));
            StatusSeverity = conflict || preview.plan.Items.Count == 0 || Issues.Count > 0 ? StatusKind.Warning
                : checkedDestination ? StatusKind.Success : StatusKind.Info;
            Status = conflict ? "Resolve the conflicts to continue."
                : preview.plan.Items.Count == 0 ? "No selected items can be grouped."
                : needsDestination ? "Choose a destination to check for conflicts."
                : !checkedDestination ? "Refresh to check the new destination for conflicts."
                : $"{preview.plan.Items.Count} ready · {Issues.Count} skipped";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            if (!token.IsCancellationRequested)
            {
                SetTree([], []);
                Issues = [];
                StatusSeverity = StatusKind.Failure;
                Status = error.Message;
            }
        }
        finally
        {
            if (work.Finish(requestWork)) PreviewProgress.Finish();
        }
    }

    private TrackGroupingOptions BuildOptions() => new()
    {
        UseSelectedFolderRoots = UsesSelectedFolderRoots,
        WholeFolders = FolderHandling == 1,
        Recurse = ScanFolders && Recurse,
        Move = Move,
        TrailingDigits = UsesTrailingDigits ? ReadInteger(TrailingDigits, "trailing digits") : 2,
        RangeSize = UsesRanges ? ReadInteger(RangeSize, "range size", minimum: 1) : 0,
        RangeStart = UsesRanges ? ReadInteger(RangeStart, "range start") : 1,
        CreateParents = UsesTrailingDigits && CreateParents,
        MaxParentLevels = UsesTrailingDigits && CreateParents ? ReadInteger(MaxParentLevels, "maximum parent levels") : 0,
        SkipSingleChildParents = SkipSingleChildParents,
        Mask = MaskStyle switch { 1 => "X", 2 => "#", 3 => "s", _ => "x" },
        IdSeparator = IdSeparatorStyle == 1 ? "" : "-",
        MinimumIdDigits = ReadInteger(MinimumIdDigits, "minimum ID digits"),
        RangeSeparator = UsesRanges ? RangeSeparatorStyle switch { 1 => " to ", 2 => CustomRangeSeparator ?? "", _ => " - " } : " - "
    };

    private static int ReadInteger(decimal? value, string label, int minimum = 0) =>
        value is { } number && number >= minimum && number <= int.MaxValue && decimal.Truncate(number) == number
            ? (int)number : throw new ArgumentException($"Enter a whole number for {label}.");
}
