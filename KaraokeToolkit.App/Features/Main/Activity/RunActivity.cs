using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Reporting;

namespace KaraokeToolkit.App.Features.Main.Activity;

public sealed record ActivityEntry(string Time, string Message);

/// <summary>Owns the activity rows, item counts and timing shown for a desktop run.</summary>
public sealed partial class RunActivity : ObservableObject
{
    private readonly Func<string?> currentElapsed;
    private readonly ObservableCollection<ActivityEntry> entries = [];
    private string lastProgressMessage = "";
    private string? root;
    private int foundItems;
    private int? completedItems;

    internal RunActivity(Func<string?> currentElapsed)
    {
        this.currentElapsed = currentElapsed;
        Entries = new(entries);
    }

    public ReadOnlyObservableCollection<ActivityEntry> Entries { get; }
    internal event NotifyCollectionChangedEventHandler? EntriesChanged
    {
        add => entries.CollectionChanged += value;
        remove => entries.CollectionChanged -= value;
    }

    public string ItemCount => completedItems is int completed
        ? $"{completed:N0} of {foundItems:N0} {(foundItems == 1 ? "item" : "items")}"
        : $"{foundItems:N0} {(foundItems == 1 ? "item" : "items")} found";
    [ObservableProperty] public partial string Elapsed { get; private set; } = "00:00:00";
    [ObservableProperty] public partial string RemainingTime { get; private set; } = "—";
    [ObservableProperty] public partial string Throughput { get; private set; } = "—";

    internal void Reset(string source)
    {
        entries.Clear();
        lastProgressMessage = "";
        root = string.IsNullOrWhiteSpace(source) ? null
            : Directory.Exists(source) ? Path.GetFullPath(source)
            : Path.GetDirectoryName(Path.GetFullPath(source));
    }

    internal void SetElapsed(string elapsed) => Elapsed = elapsed;

    internal void UpdateEstimate(ProcessingEstimate? estimate)
    {
        long maxWholeSeconds = TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerSecond;
        RemainingTime = estimate is { } value
            ? ProcessingRun.FormatDuration(TimeSpan.FromSeconds(Math.Min(Math.Ceiling(value.RemainingSeconds), maxWholeSeconds)))
            : "—";
        Throughput = estimate?.ItemsPerSecond switch
        {
            null => "—",
            < 0.1 => "<0.1 items/s",
            double rate => $"{rate:N1} items/s"
        };
    }

    internal void UpdateItemCount(int found, int? completed)
    {
        if (completed is int count) completed = Math.Clamp(count, 0, found);
        if (found == foundItems && completed == completedItems) return;
        foundItems = found;
        completedItems = completed;
        OnPropertyChanged(nameof(ItemCount));
    }

    internal void Complete(ConversionResult result) => UpdateItemCount(result.Found,
        result.Cancelled ? result.Files.Count(file => !file.IsMetadata && file.Status != ConversionStatus.Cancelled) : result.Found);

    internal void Complete(ExecutionResult result) => UpdateItemCount(result.Found,
        result.Report.Cancelled ? result.Report.Entries.Count(entry => entry.Status is "Succeeded" or "Failed" or "Skipped" or "Blocked") : result.Found);

    internal string? ProgressMessage(ConversionProgress report)
    {
        UpdateItemCount(report.Found, report.IsIndeterminate ? null : report.Completed);
        if (!report.ShowInActivity || IsRoutineSkip(report.ActivityLabel, report.ActivityDetail)) return null;
        return report is { ActivityLabel: { } label, ActivitySource: { } source }
            ? FormatMessage(label, source, report.ActivityDetail) : report.Message;
    }

    internal void AddProgress(string message)
    {
        if (lastProgressMessage == message) return;
        Add(message);
        lastProgressMessage = message;
    }

    internal void Add(string message) => entries.Add(new(currentElapsed() ?? Elapsed, message));

    // Completion can suppress progress callbacks still waiting on the UI dispatcher.
    internal void AppendIssues(IEnumerable<ConversionFileResult> files, string prefix = "")
    {
        var logged = entries.Select(entry => entry.Message).ToHashSet(StringComparer.Ordinal);
        foreach (var file in files)
        {
            string label = file.Warning == null ? file.Status.ToString() : "Warning";
            string detail = file.Warning ?? file.Message;
            if ((file.Warning == null && file.Status is not (ConversionStatus.Skipped or ConversionStatus.Failed)) || IsRoutineSkip(label, detail))
                continue;
            string message = FormatMessage(prefix + label, file.Source, detail);
            if (logged.Add(message)) Add(message);
        }
    }

    internal void AppendReportEntries(IEnumerable<ReportEntry> reportEntries)
    {
        var logged = entries.Select(entry => entry.Message).ToHashSet(StringComparer.Ordinal);
        foreach (var entry in reportEntries)
        {
            string message = entry.Status == "Succeeded" ? FormatMessage("Processing", entry.Source, null)
                : FormatMessage(entry.Status, entry.Source, entry.Message);
            if (logged.Add(message)) Add(message);
        }
    }

    private static bool IsRoutineSkip(string? label, string? detail)
        => label == nameof(ConversionStatus.Skipped) && detail == "Names already clean.";

    private string FormatMessage(string label, string source, string? detail)
    {
        string path = RelativePath(source, root);
        string? reason = detail?.Split(['\r', '\n'], 2)[0].Trim();
        return string.IsNullOrWhiteSpace(reason) ? $"{label}: {path}" : $"{label}: {path} — {reason}";
    }

    private static string RelativePath(string source, string? root)
    {
        if (root == null || !Path.IsPathFullyQualified(source)) return source;
        string relative = Path.GetRelativePath(root, source);
        if (relative == ".")
        {
            string folder = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
            return folder.Length == 0 ? root : folder;
        }
        if (Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return source;
        return relative.Replace(Path.DirectorySeparatorChar, '/');
    }
}
