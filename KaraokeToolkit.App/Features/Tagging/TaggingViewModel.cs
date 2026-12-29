using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KaraokeToolkit.App.Shared;
using KaraokeToolkit.App.Shared.Previews;
using KaraokeToolkit.Core.Tagging;

namespace KaraokeToolkit.App.Features.Tagging;

public sealed record TaggingRequest(string Pattern, IReadOnlyList<TaggingPlanItem> Files, TaggingOptions Options);

/// <summary>Editable preview; source fingerprints remain attached when users correct parsed fields.</summary>
public partial class TaggingRow(TaggingPlanItem preview) : ObservableObject
{
    public PreviewChoice? Approval { get; init; }
    public TaggingPlanItem Preview { get; } = preview;
    public string Name => System.IO.Path.GetFileName(Preview.Path);
    public string Path => Preview.Path;
    public string Existing => Preview.Error ?? $"Current: {Preview.Existing?.Album ?? "—"} / {Preview.Existing?.Track?.ToString() ?? "—"} / {Preview.Existing?.Artist ?? "—"} / {Preview.Existing?.Title ?? "—"}";
    [ObservableProperty] private string album = preview.Tags?.Album ?? "";
    [ObservableProperty] private string track = preview.Tags?.Track?.ToString(CultureInfo.InvariantCulture) ?? "";
    [ObservableProperty] private string artist = preview.Tags?.Artist ?? "";
    [ObservableProperty] private string title = preview.Tags?.Title ?? "";
    internal bool HasEdits => Approval?.Included == false || Album != (Preview.Tags?.Album ?? "")
        || Track != (Preview.Tags?.Track?.ToString(CultureInfo.InvariantCulture) ?? "")
        || Artist != (Preview.Tags?.Artist ?? "") || Title != (Preview.Tags?.Title ?? "");
    public TaggingPlanItem ToPreview()
    {
        uint? number = null;
        if (!string.IsNullOrWhiteSpace(Track))
        {
            if (!uint.TryParse(Track, NumberStyles.None, CultureInfo.InvariantCulture, out uint parsed))
                throw new FormatException($"{Name}: Track must be a whole number of 0 or greater.");
            number = parsed;
        }
        string? Value(string input, string? original) => string.IsNullOrWhiteSpace(input) && original == null ? null : input.Trim();
        return Preview with { Tags = new(Value(Album, Preview.Tags!.Album), number, Value(Artist, Preview.Tags.Artist), Value(Title, Preview.Tags.Title)) };
    }
}

public partial class TaggingViewModel(IReadOnlyList<string> inputs, bool recurse, IReadOnlyList<string> patterns, string initialPattern) : SelectablePreviewViewModel
{
    private readonly KaraokeTaggingService service = new();
    private readonly string originalPattern = initialPattern;
    private readonly PreviewWork<IReadOnlyList<TaggingPlanItem>> work = new();
    private Action<string, int, int>? reportProgress;
    private string? previewPattern;
    public IReadOnlyList<string> Patterns { get; } = patterns;
    [ObservableProperty] public partial IReadOnlyList<TaggingRow> Rows { get; private set; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasIssues))]
    public partial IReadOnlyList<TaggingRow> Issues { get; private set; } = [];
    internal Task PendingPreview { get; private set; } = Task.CompletedTask;
    public PreviewProgress PreviewProgress { get; } = new();
    internal string RecoveryNotice { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply))] private string pattern = initialPattern;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply)), NotifyPropertyChangedFor(nameof(CanPreview)), NotifyCanExecuteChangedFor(nameof(PreviewCommand))]
    private bool busy;
    [ObservableProperty] private StatusKind statusSeverity;
    [ObservableProperty] private string status = "Preview the filename tags before applying them.";
    [ObservableProperty] private bool fillEmptyOnly;
    [ObservableProperty] private bool clearComments = true;
    [ObservableProperty] private bool clearOtherDescriptiveTags = true;
    public bool CanPreview => !Busy;
    public override bool CanApply => !Busy && previewPattern == Pattern && Selection.SelectedCount > 0;
    public bool HasIssues => Issues.Count > 0;
    internal bool HasEdits => Pattern != originalPattern || FillEmptyOnly || !ClearComments
        || !ClearOtherDescriptiveTags || Rows.Any(row => row.HasEdits);

    partial void OnPatternChanged(string value)
    {
        if (work.CanUpdate) PendingPreview = UpdatePreviewAsync(refresh: false, CancellationToken.None);
    }

    [RelayCommand(CanExecute = nameof(CanPreview))]
    public Task PreviewAsync(CancellationToken token = default) => UpdatePreviewAsync(refresh: true, token);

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
        string pattern = Pattern;
        Busy = true;
        previewPattern = null;
        StatusSeverity = StatusKind.Info;
        Status = "Updating preview…";
        reportProgress = PreviewProgress.Begin(status => Status = status);
        try
        {
            if (!refresh) await Task.Delay(PreviewWork<IReadOnlyList<TaggingPlanItem>>.EditDelay, cancellation);
            var scan = work.ReadAsync(PreviewProgress, (scanToken, rows) => service.ReadInputsAsync(inputs, recurse, scanToken, (completed, total) =>
            {
                if (!scanToken.IsCancellationRequested) reportProgress?.Invoke("Reading media tags", completed, total);
            }, item => rows.Add(item.Path, item.Error ?? (item.Existing is { } tags
                ? $"Current: {tags.Album ?? "—"} / {tags.Track?.ToString() ?? "—"} / {tags.Artist ?? "—"} / {tags.Title ?? "—"}"
                : "No tags"))), cancellation);
            if (!scan.IsCompleted) Status = "Scanning inputs for media…";
            var sources = await scan;
            var result = await Task.Run(() =>
            {
                var ready = new List<TaggingPlanItem>();
                var issues = new List<TaggingRow>();
                foreach (var preview in KaraokeTaggingService.Plan(sources, pattern))
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (preview.CanApply) ready.Add(preview);
                    else issues.Add(new(preview));
                }
                return (ready, issues);
            }, cancellation);
            cancellation.ThrowIfCancellationRequested();
            Selection.SetChoices(result.ready.Select(row => row.Path));
            Rows = result.ready.Select(row => new TaggingRow(row) { Approval = Selection.Choice(row.Path) }).ToArray();
            Issues = result.issues;
            previewPattern = pattern;
            StatusSeverity = Rows.Count == 0 || HasIssues ? StatusKind.Warning : StatusKind.Success;
            Status = $"{Rows.Count} ready · {Issues.Count} skipped";
            if (RecoveryNotice.Length > 0)
            {
                Status = $"{RecoveryNotice} {Status}";
                RecoveryNotice = "";
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!cancellation.IsCancellationRequested)
            {
                Rows = [];
                Issues = [];
                Selection.SetChoices([]);
                StatusSeverity = StatusKind.Failure;
                Status = error.Message;
            }
        }
        finally
        {
            if (work.Finish(requestWork))
            {
                if (cancellation.IsCancellationRequested) Status = "Preview cancelled.";
                PreviewProgress.Finish();
                Busy = false;
            }
        }
    }

    public TaggingRequest? BuildRequest()
    {
        if (!CanApply)
        {
            StatusSeverity = StatusKind.Warning;
            Status = Busy || previewPattern != Pattern
                ? "Refresh the preview before applying tags."
                : "Select at least one file to tag.";
            return null;
        }
        try
        {
            var files = Rows.Where(row => row.Approval!.Included).Select(row => row.ToPreview())
                .Concat(Issues.Select(row => row.Preview)).ToArray();
            return new(Pattern, files, new(FillEmptyOnly, ClearComments, ClearOtherDescriptiveTags));
        }
        catch (FormatException error) { StatusSeverity = StatusKind.Warning; Status = error.Message; return null; }
    }
}
