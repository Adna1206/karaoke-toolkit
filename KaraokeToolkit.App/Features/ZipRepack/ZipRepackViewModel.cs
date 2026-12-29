using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KaraokeToolkit.App.Features.Settings;
using KaraokeToolkit.App.Shared;
using KaraokeToolkit.App.Shared.Previews;
using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;

namespace KaraokeToolkit.App.Features.ZipRepack;

internal sealed record ZipRepackSubmission(string[] Inputs, ConversionOptions Options);

public sealed record ZipRepackRow(string Source, string? Destination, ZipRepackSource? Archive,
    ZipMemberRename[] Changes, string? Note)
{
    public bool Ready => Destination != null;
    public bool HasNote => Note != null;
    public string SourceName => Path.GetFileName(Source);
    public string? OutputName => Path.GetFileName(Destination);
    public PreviewChoice? Approval { get; internal set; }
    public IEnumerable<ZipMemberRename> Members => Archive?.Members(Changes) ?? [];
}

public sealed partial class ZipRepackViewModel : ObservableObject
{
    private sealed record Scan(string Source, ZipRepackSource? Archive, string? Error);
    private readonly PreviewWork<Scan[]> work = new();
    private readonly string[] inputs;

    public ZipRepackViewModel(string[] inputs, ConversionOptions options)
    {
        this.inputs = inputs;
        Settings = new(options);
        Settings.PropertyChanged += (_, e) =>
        {
            if (!work.CanUpdate) return;
            if (e.PropertyName is nameof(Settings.DeleteOriginals) or nameof(Settings.RenameRepackMembers))
                PendingPreview = PreviewAsync(false, default);
        };
        Selection.Changed += () => OnPropertyChanged(nameof(CanApply));
    }

    public SettingsViewModel Settings { get; }
    public PreviewSelection Selection { get; } = new();
    public PreviewProgress Progress { get; } = new();
    [ObservableProperty] public partial ZipRepackRow[] Rows { get; private set; } = [];
    public bool HasContents => Selected?.Archive != null;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasContents))] public partial ZipRepackRow? Selected { get; set; }
    [ObservableProperty] public partial string Status { get; private set; } = "";
    [ObservableProperty] public partial StatusKind StatusSeverity { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanApply))]
    public partial bool IsBusy { get; private set; }
    public bool CanApply => !IsBusy && Selection.SelectedCount > 0;
    internal bool HasEdits => Settings.HasChanges || Selection.HasExclusions;
    internal Task PendingPreview { get; private set; } = Task.CompletedTask;

    [RelayCommand]
    internal Task RefreshAsync(CancellationToken token = default) => PreviewAsync(true, token);

    private async Task PreviewAsync(bool refresh, CancellationToken token)
    {
        using var request = work.Begin(refresh, token);
        if (request == null) return;
        IsBusy = true;
        StatusSeverity = StatusKind.Info;
        Status = "Reading ZIP directories…";
        var options = Settings.ToOptions();
        var cancellation = request.Token;
        var progress = Progress.Begin(message => Status = message);
        try
        {
            var scan = await work.ReadAsync(Progress, (ct, loading) => Task.Run(async () =>
            {
                var sources = InputSelection.Plan(OperationId.RepackZip, inputs, options.RecurseFolders, ct)
                    .SelectMany(batch => batch.Sources).ToArray();
                var items = new List<Scan>();
                foreach (string path in sources)
                {
                    ct.ThrowIfCancellationRequested();
                    try { items.Add(new(path, await ZipRepackSource.ReadAsync(path, ct), null)); }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        items.Add(new(path, null, error.Message));
                    }
                    loading.Add(path, items[^1].Error ?? $"{items[^1].Archive!.EntryCount:N0} ZIP entries");
                    progress("Reading ZIP directories", items.Count, sources.Length);
                }
                return items.ToArray();
            }, ct), cancellation);
            var rows = await Task.Run(() => scan.Select(item =>
            {
                cancellation.ThrowIfCancellationRequested();
                if (item.Archive is not { } archive)
                    return new ZipRepackRow(item.Source, null, null, [], item.Error);
                try
                {
                    var plan = archive.Plan(options);
                    string? note = plan.Warning;
                    if (!options.DeleteOldFiles && File.Exists(plan.Destination))
                        note = ("Copy already exists. " + note).TrimEnd();
                    return new ZipRepackRow(item.Source, plan.Destination, archive, plan.Changes, note);
                }
                catch (InvalidDataException error) { return new(item.Source, null, archive, [], error.Message); }
            }).ToArray(), cancellation);
            cancellation.ThrowIfCancellationRequested();
            string? selected = Selected?.Source;
            var ready = rows.Where(row => row.Ready).ToArray();
            Selection.SetChoices(ready.Select(row => row.Source));
            foreach (var row in ready) row.Approval = Selection.Choice(row.Source);
            Rows = rows;
            Selected = rows.FirstOrDefault(row => row.Source == selected) ?? ready.FirstOrDefault() ?? rows.FirstOrDefault();
            int skipped = rows.Length - ready.Length;
            StatusSeverity = skipped > 0 ? StatusKind.Warning : StatusKind.Info;
            Status = rows.Length == 0 ? "No ZIP files found." : $"{ready.Length:N0} ready · {skipped:N0} skipped";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (cancellation.IsCancellationRequested) return;
            Rows = [];
            Selected = null;
            Selection.SetChoices([]);
            StatusSeverity = StatusKind.Failure;
            Status = error.Message;
        }
        finally
        {
            if (work.Finish(request))
            {
                Progress.Finish();
                IsBusy = false;
            }
        }
    }

    internal void StopPreview()
    {
        work.Stop();
        Progress.Finish();
    }

    internal async Task<ZipRepackSubmission?> BuildSubmissionAsync()
    {
        if (!CanApply) return null;
        using var request = work.Begin(false, default);
        if (request == null) return null;
        var approved = Rows.Where(row => row.Approval?.Included == true).ToArray();
        var options = Settings.ToOptions();
        IsBusy = true;
        var progress = Progress.Begin(message => Status = message);
        try
        {
            await Task.Run(() =>
            {
                for (int i = 0; i < approved.Length; i++)
                {
                    request.Token.ThrowIfCancellationRequested();
                    approved[i].Archive!.CheckUnchanged();
                    progress("Checking ZIPs", i + 1, approved.Length);
                }
            }, request.Token);
            request.Token.ThrowIfCancellationRequested();
            return new(approved.Select(row => row.Source).ToArray(), options);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            StatusSeverity = StatusKind.Failure;
            Status = error.Message;
            return null;
        }
        finally
        {
            if (work.Finish(request))
            {
                Progress.Finish();
                IsBusy = false;
            }
        }
    }
}
