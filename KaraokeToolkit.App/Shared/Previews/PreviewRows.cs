using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Collections;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using KaraokeToolkit.Core.Audio.Adjustment;

namespace KaraokeToolkit.App.Shared.Previews;

public sealed partial class ScanningRow(string source, string initialDetail) : ObservableObject
{
    public string Source { get; } = source;
    public string Name => Path.GetFileName(Source);
    [ObservableProperty] private string detail = initialDetail;
}

/// <summary>One sequential scan feeds a read-only list. Only the UI thread publishes batches.</summary>
public sealed partial class PreviewRows : ObservableObject, IProgress<AudioScanUpdate>
{
    private readonly List<ScanningRow> pending = [];
    private bool scheduled, stopped;
    private string? completion;
    public AvaloniaList<ScanningRow> Items { get; } = [];
    [ObservableProperty] public partial bool HasRows { get; private set; }

    void IProgress<AudioScanUpdate>.Report(AudioScanUpdate item)
    {
        if (!item.Completed) Add(item.Source, "Measuring…");
        else if (item.Error != null) Complete(item.Error);
        else if (item.Duration is { } duration)
            Complete($"{item.Format ?? Path.GetExtension(item.Source).TrimStart('.').ToUpperInvariant()} · {TimeSpan.FromSeconds(Math.Round(duration.TotalSeconds)):hh\\:mm\\:ss}");
        else Complete($"{item.Lufs?.ToString("0.00") ?? "—"} LUFS · {item.PeakDbtp?.ToString("0.00") ?? "—"} dBTP");
    }

    internal void Folder(string path, int count) => Add(path, $"{count:N0} entries");

    internal void Add(string path, string detail)
    {
        lock (pending)
        {
            if (stopped) return;
            pending.Add(new(path, detail));
            Schedule();
        }
    }

    internal void Complete(string detail)
    {
        lock (pending)
        {
            if (stopped) return;
            if (pending.Count > 0) pending[^1].Detail = detail;
            else
            {
                completion = detail;
                Schedule();
            }
        }
    }

    private void Schedule()
    {
        if (scheduled) return;
        scheduled = true;
        Dispatcher.UIThread.Post(Publish, DispatcherPriority.Background);
    }

    private void Publish()
    {
        lock (pending)
        {
            if (stopped) return;
            if (pending.Count == 0 && completion == null)
            {
                scheduled = false;
                return;
            }
        }
        Flush();
        DispatcherTimer.RunOnce(Publish, PreviewProgress.Interval, DispatcherPriority.Background);
    }

    internal void Flush()
    {
        ScanningRow[] batch;
        string? detail;
        lock (pending)
        {
            if (stopped) return;
            batch = pending.ToArray();
            pending.Clear();
            detail = completion;
            completion = null;
        }
        if (detail != null && Items.Count > 0) Items[^1].Detail = detail;
        if (batch.Length == 0) return;
        Items.AddRange(batch);
        HasRows = true;
    }

    internal void Stop()
    {
        lock (pending)
        {
            stopped = true;
            pending.Clear();
        }
        HasRows = false;
        Items.Clear();
    }
}
