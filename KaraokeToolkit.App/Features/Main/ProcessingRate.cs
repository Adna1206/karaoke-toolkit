using System;
using KaraokeToolkit.Core.Conversion;

namespace KaraokeToolkit.App.Features.Main;

internal readonly record struct ProcessingEstimate(double RemainingSeconds, double ItemsPerSecond);

/// <summary>Estimates the current batch from changes in its completed count and a monotonic clock.</summary>
internal sealed class ProcessingRate(TimeProvider clock)
{
    private static readonly TimeSpan WarmupInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(1);
    private const double RateHalfLifeSeconds = 3;
    private const double MinimumStaleSeconds = 9;
    private int total, completed, sampledCompleted;
    private long sampledAt, lastCompletionAt;
    private double? rate;

    internal ProcessingEstimate? Estimate { get; private set; }

    internal void Observe(ConversionProgress progress)
    {
        if (progress.IsIndeterminate || progress.Completed >= progress.Found)
        {
            Reset();
            return;
        }

        long now = clock.GetTimestamp();
        if (progress.Found != total || progress.Completed < completed)
        {
            Reset();
            total = progress.Found;
            sampledCompleted = progress.Completed;
            sampledAt = lastCompletionAt = now;
        }
        else if (progress.Completed > completed)
            lastCompletionAt = now;

        completed = progress.Completed;
    }

    internal void Sample()
    {
        if (total == 0) return;
        long now = clock.GetTimestamp();
        if (rate is double current && clock.GetElapsedTime(lastCompletionAt, now).TotalSeconds >= Math.Max(MinimumStaleSeconds, 3 / current))
            Estimate = null;

        TimeSpan elapsed = clock.GetElapsedTime(sampledAt, now);
        int advanced = completed - sampledCompleted;
        if (elapsed < (rate == null ? WarmupInterval : SampleInterval) || advanced < (rate == null ? 3 : 1)) return;

        double recentRate = advanced / elapsed.TotalSeconds;
        // Retain half the previous rate's weight per half-life, even when samples arrive unevenly.
        double previousWeight = Math.Pow(0.5, elapsed.TotalSeconds / RateHalfLifeSeconds);
        rate = rate is double previous ? previous * previousWeight + recentRate * (1 - previousWeight) : recentRate;
        Estimate = new((total - completed) / rate.Value, rate.Value);
        sampledAt = now;
        sampledCompleted = completed;
    }

    internal void Reset()
    {
        total = 0;
        Estimate = null;
        rate = null;
    }
}
