using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;

namespace KaraokeToolkit.App.Shared.Processing;

/// <summary>Interpolate only toward measured progress. A new item resets immediately.</summary>
public sealed class ItemProgressBar : ProgressBar
{
    protected override Type StyleKeyOverride => typeof(ProgressBar);
    public static readonly StyledProperty<int> PercentProperty =
        AvaloniaProperty.Register<ItemProgressBar, int>(nameof(Percent));
    public int Percent { get => GetValue(PercentProperty); set => SetValue(PercentProperty, value); }

    private double start;
    private long timestamp;
    private bool pending;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != PercentProperty) return;
        if (Percent <= change.GetOldValue<int>() || TopLevel.GetTopLevel(this) is not { } window)
        {
            Value = start = Percent;
            return;
        }
        start = Value;
        timestamp = Stopwatch.GetTimestamp();
        if (pending) return;
        pending = true;
        window.RequestAnimationFrame(Advance);
    }

    private void Advance(TimeSpan _)
    {
        double fraction = Math.Min(1, Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds / 120);
        Value = start + (Percent - start) * fraction;
        if (fraction < 1 && Value < Percent && TopLevel.GetTopLevel(this) is { } window)
            window.RequestAnimationFrame(Advance);
        else pending = false;
    }
}
