using System;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace KaraokeToolkit.App.Shared.Previews;

// Preview callbacks already marshal batched changes to the dispatcher.
internal sealed class ScanProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}

public sealed partial class PreviewProgress : ObservableObject
{
    [ObservableProperty] public partial bool IsVisible { get; private set; }
    [ObservableProperty] public partial bool IsIndeterminate { get; private set; }
    [ObservableProperty] public partial double Percent { get; private set; }

    private object? current;
    internal static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);
    [ObservableProperty] public partial PreviewRows Rows { get; private set; } = new();

    private bool reusableScan;

    internal PreviewRows StartRows(bool reusable = false)
    {
        Rows.Stop();
        reusableScan = reusable;
        return Rows = new();
    }

    internal Action<string, int, int> Begin(Action<string> setStatus)
    {
        // Edits replace proposed destinations but can share the in-flight input scan.
        if (!reusableScan) Rows.Stop();
        var preview = new object();
        current = preview;
        Percent = 0;
        IsIndeterminate = true;
        IsVisible = true;
        string? lastStage = null;
        long lastUpdate = 0;

        return (stage, completed, total) =>
        {
            if (stage == lastStage && Stopwatch.GetElapsedTime(lastUpdate) < Interval)
                return;
            lastStage = stage;
            lastUpdate = Stopwatch.GetTimestamp();

            Dispatcher.UIThread.Post(() =>
            {
                if (!ReferenceEquals(current, preview))
                    return;
                Percent = total > 0 ? Math.Clamp(100.0 * completed / total, 0, 100) : 0;
                IsIndeterminate = total <= 0;
                setStatus(total > 0 ? $"{stage} · {completed:N0} of {total:N0} · {(int)Percent}%" : stage + "…");
            });
        };
    }

    internal void Finish()
    {
        current = null;
        Rows.Stop();
        IsVisible = false;
    }
}
