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
using KaraokeToolkit.Core.Audio.Adjustment;
using KaraokeToolkit.Core.Conversion;

namespace KaraokeToolkit.App.Features.AudioTempo;

public sealed record TempoPreviewRow(AudioGainRow Row)
{
    public PreviewChoice? Approval { get; init; }
    public bool IsSelectable => Row.Status is AudioGainStatus.Ready or AudioGainStatus.Limited;
    public string FileName => Path.GetFileName(Row.Source);
    public string Format => Path.GetExtension(Row.Source).TrimStart('.').ToUpperInvariant();
    public string Current => Row.TempoPercent.HasValue ? "100%" : "—";
    public string Target => Percent(Row.TempoPercent);
    public string CurrentDuration => Duration(Row.SourceDuration);
    public string EstimatedDuration => Duration(Row.OutputDuration);
    public string Maximum => Percent(Row.MaximumSupportedTempoPercent);
    public string Early => Milliseconds(Row.WorstEarlyMilliseconds);
    public string Late => Milliseconds(Row.WorstLateMilliseconds);
    public string Details
    {
        get
        {
            var details = new List<string> { Row.Source, Row.Message };
            if (Row.Output is { } output) details.Add($"Output\n{output}");
            if (Row.GraphicsOutput is { } graphics) details.Add($"CDG output\n{graphics}");
            if (!Row.ExportVideo && Row.AudioFormat is { } format) details.Add($"Audio format retained · {format}");
            if (Row.MinimumWorstShiftMilliseconds is { } shift) details.Add($"Smallest worst timing shift · {Milliseconds(shift)} ms");
            if (Row.WorstEarlyAtMilliseconds is { } early && Row.WorstEarlyMilliseconds > 0)
                details.Add($"Maximum early shift at {Position(early)} · {Early} ms");
            if (Row.WorstLateAtMilliseconds is { } late && Row.WorstLateMilliseconds > 0)
                details.Add($"Maximum late shift at {Position(late)} · {Late} ms");
            return string.Join("\n", details);
        }
    }

    private static string Percent(decimal? value) => value is decimal percent ? $"{percent:0.#}%" : "—";
    private static string Milliseconds(decimal? value) => value is decimal milliseconds ? $"{milliseconds:0.###}" : "—";
    private static string Duration(TimeSpan? time) => time is { } value
        ? value.ToString(value.TotalHours < 1 ? @"mm\:ss\.f" : value.TotalHours < 24 ? @"h\:mm\:ss" : @"d\.hh\:mm\:ss") : "—";
    private static string Position(decimal milliseconds) => TimeSpan.FromMilliseconds((double)milliseconds).ToString(@"hh\:mm\:ss\.fff");
}

public sealed partial class AudioTempoViewModel(IReadOnlyList<string> inputs, bool recurse, string? outputFolder,
    OverwritePolicy overwrite = OverwritePolicy.Ask, ConversionOptions? videoSettings = null) : SelectablePreviewViewModel
{
    private static readonly AudioTempoOptions Defaults = new();
    private readonly string? initialOutputFolder = outputFolder;
    private readonly AudioGainService service = new();
    private readonly PreviewWork<AudioGainScan> work = new();
    private AudioGainPlan? preview;
    public string Title => "Change Tempo";
    [ObservableProperty] public partial bool HasAudioGraphics { get; private set; }

    public PreviewProgress PreviewProgress { get; } = new();
    [ObservableProperty] public partial string? TempoText { get; set; } = Defaults.TempoPercent.ToString(CultureInfo.CurrentCulture);
    [ObservableProperty] public partial string? ToleranceText { get; set; } = Defaults.ToleranceMilliseconds.ToString(CultureInfo.CurrentCulture);
    private readonly ConversionOptions video = videoSettings ?? new();
    public string VideoHelp => $"Use {video.VideoContainer}, {video.VideoResolution}, {video.VideoFrameRate} fps when the CDG cannot fit the timing limits. Video exports always keep the originals.";
    [ObservableProperty] public partial bool ExportVideo { get; set; }
    [ObservableProperty] public partial bool AllowCatchUp { get; set; }
    [ObservableProperty] public partial bool ShowTimingDetails { get; set; }
    [ObservableProperty] public partial string? MaximumDelayText { get; set; } = Defaults.MaximumDelayMilliseconds.ToString(CultureInfo.CurrentCulture);
    [ObservableProperty, NotifyPropertyChangedFor(nameof(OutputFolderLabel), nameof(CanUseInputFolders))]
    public partial string? OutputFolder { get; set; } = outputFolder;
    [ObservableProperty] public partial bool DeleteOriginals { get; set; }
    public string OutputFolderLabel => OutputFolder ?? "Same as each input";
    public bool CanUseInputFolders => OutputFolder != null;
    [ObservableProperty] public partial string Status { get; private set; } = "Reading tracks…";
    [ObservableProperty] public partial StatusKind StatusSeverity { get; private set; } = StatusKind.Info;
    [ObservableProperty] public partial string MaximumHelp { get; private set; } = MaximumSpeedHelp(Defaults.ToleranceMilliseconds);
    [ObservableProperty] public partial IReadOnlyList<TempoPreviewRow> Rows { get; private set; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasIssues))]
    public partial IReadOnlyList<TempoPreviewRow> Issues { get; private set; } = [];
    public bool HasIssues => Issues.Count > 0;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply), nameof(CanRefresh)), NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    public partial bool IsBusy { get; private set; }
    public string TempoHelp => $"100% is the input tempo. Enter 50–200% in steps of {0.1m:0.0}%.";
    public bool CanRefresh => !IsBusy;
    public override bool CanApply => !IsBusy && preview != null && Selection.SelectedCount > 0;
    internal Task PendingPreview { get; private set; } = Task.CompletedTask;
    internal bool HasEdits => TempoText != Defaults.TempoPercent.ToString(CultureInfo.CurrentCulture) ||
        ToleranceText != Defaults.ToleranceMilliseconds.ToString(CultureInfo.CurrentCulture) || AllowCatchUp || ExportVideo ||
        MaximumDelayText != Defaults.MaximumDelayMilliseconds.ToString(CultureInfo.CurrentCulture) ||
        OutputFolder != initialOutputFolder || DeleteOriginals || Selection.HasExclusions;

    partial void OnTempoTextChanged(string? value) => UpdatePreview();
    partial void OnToleranceTextChanged(string? value) => UpdatePreview();
    partial void OnExportVideoChanged(bool value) => UpdatePreview();
    partial void OnAllowCatchUpChanged(bool value) => UpdatePreview();
    partial void OnMaximumDelayTextChanged(string? value) => UpdatePreview();
    partial void OnOutputFolderChanged(string? value) => UpdatePreview();
    partial void OnDeleteOriginalsChanged(bool value) => UpdatePreview();

    private void UpdatePreview()
    {
        if (work.CanUpdate) PendingPreview = UpdatePreviewAsync(refresh: false, CancellationToken.None);
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    internal Task RefreshAsync(CancellationToken token = default) => UpdatePreviewAsync(refresh: true, token);

    internal void StopPreview()
    {
        preview = null;
        work.Stop();
        PreviewProgress.Finish();
        IsBusy = false;
        OnPropertyChanged(nameof(CanApply));
    }

    private async Task UpdatePreviewAsync(bool refresh, CancellationToken token)
    {
        using var request = work.Begin(refresh, token);
        if (request == null) return;
        var cancellation = request.Token;
        preview = null;
        IsBusy = true;
        Status = "Updating tempo preview…";
        StatusSeverity = StatusKind.Info;
        var report = PreviewProgress.Begin(message => Status = message);
        try
        {
            if (!refresh) await Task.Delay(PreviewWork<AudioGainScan>.EditDelay, cancellation);
            cancellation.ThrowIfCancellationRequested();
            var progress = new ScanProgress<ConversionProgress>(item => report("Reading tracks", item.Completed, item.Found));
            var reading = work.ReadAsync(PreviewProgress, (scanToken, rows) => Task.Run(() =>
                service.ScanTempoAsync(inputs, recurse, progress, scanToken, rows), scanToken), cancellation);
            if (!reading.IsCompleted) Status = "Reading tracks…";
            var scan = await reading;
            cancellation.ThrowIfCancellationRequested();
            HasAudioGraphics = scan.HasAudioGraphics;
            if (!HasAudioGraphics) ShowTimingDetails = false;
            var options = new AudioTempoOptions
            {
                TempoPercent = ReadNumber(TempoText, "tempo"),
                ToleranceMilliseconds = HasAudioGraphics ? ReadNumber(ToleranceText, "timing tolerance") : Defaults.ToleranceMilliseconds,
                VideoFallback = HasAudioGraphics && ExportVideo ? video : null,
                AllowCatchUp = HasAudioGraphics && AllowCatchUp,
                MaximumDelayMilliseconds = HasAudioGraphics && AllowCatchUp
                    ? ReadNumber(MaximumDelayText, "maximum delay") : Defaults.MaximumDelayMilliseconds
            };
            options.Validate();
            PreviewProgress.Begin(message => Status = message);
            Status = "Checking timing and outputs…";
            var plan = await service.PlanTempoAsync(scan, options, OutputFolder, overwrite, cancellation, DeleteOriginals);
            cancellation.ThrowIfCancellationRequested();
            PreviewProgress.Finish();
            preview = plan;
            MaximumHelp = MaximumSpeedHelp(options.ToleranceMilliseconds);
            SetRows(plan, options.TempoPercent == 100);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            if (!cancellation.IsCancellationRequested)
            {
                Selection.SetChoices([]);
                Rows = [];
                Issues = [];
                Status = error.Message;
                StatusSeverity = StatusKind.Failure;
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

    private void SetRows(AudioGainPlan plan, bool unchangedTempo)
    {
        var rows = plan.Rows.Select(row => new TempoPreviewRow(row)).ToArray();
        string[] ready = rows.Where(row => row.IsSelectable && !row.Row.UsedCatchUp).Select(row => row.Row.Source).ToArray();
        string[] catchUp = rows.Where(row => row.IsSelectable && row.Row.UsedCatchUp).Select(row => row.Row.Source).ToArray();
        Selection.SetChoices(ready, catchUp);
        // At 100%, keep the capacity results visible for tracks that can be analysed.
        bool IsIssue(TempoPreviewRow row) => !row.IsSelectable && (!unchangedTempo || row.Row.Status != AudioGainStatus.Skipped);
        Rows = rows.Where(row => !IsIssue(row))
            .Select(row => row with { Approval = row.IsSelectable ? Selection.Choice(row.Row.Source) : null }).ToArray();
        Issues = rows.Where(IsIssue).ToArray();
        int unchanged = unchangedTempo ? rows.Count(row => row.Row.Status == AudioGainStatus.Skipped) : 0;
        int unavailable = Issues.Count;
        if (unchanged > 0)
        {
            const string chooseTempo = "Choose a tempo above or below 100%.";
            Status = unavailable == 0 ? chooseTempo : $"{unavailable:N0} blocked. {chooseTempo}";
        }
        else
        {
            int exports = rows.Count(row => row.IsSelectable && row.Row.ExportVideo);
            string videoCount = exports > 0 ? $" · {exports:N0} video exports" : "";
            string catchUpCount = HasAudioGraphics ? $" · {catchUp.Length:N0} use catch-up" : "";
            Status = rows.Length == 0 ? "No Audio+G tracks or MP4 or AVI videos found." :
                $"{ready.Length:N0} ready{videoCount}{catchUpCount} · {unavailable:N0} skipped or blocked";
        }
        StatusSeverity = unavailable > 0 || catchUp.Length > 0 || rows.Length == 0 ? StatusKind.Warning : StatusKind.Info;
    }

    internal AudioGainPlan? BuildPlan() => CanApply ? preview!.SelectSources(Rows.Where(row => row.Approval is { Included: true })
        .Select(row => row.Row.Source).ToHashSet(StringComparer.Ordinal)) : null;

    private static decimal ReadNumber(string? text, string label) => decimal.TryParse(text?.Trim(),
        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out decimal value)
        ? value : throw new ArgumentException($"Enter a valid number for {label}.");

    private static string MaximumSpeedHelp(decimal tolerance) => $"Maximum tempo within the {tolerance:G29} ms timing tolerance.";
}
