using System.Globalization;

namespace KaraokeToolkit.Core.Audio;

/// <summary>Maps FFmpeg's output clock to an encoding phase, ignoring unknown or repeated timestamps.</summary>
internal sealed class FFmpegProgress(TimeSpan duration, Action<int> report)
{
    internal const string Arguments = "-stats_period 0.1 -progress pipe:1";
    private int last;

    internal void Read(string line)
    {
        const string prefix = "out_time_us=";
        if (duration <= TimeSpan.Zero || !line.StartsWith(prefix, StringComparison.Ordinal) ||
            !long.TryParse(line.AsSpan(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out long us)) return;
        int percent = (int)Math.Clamp(100.0 * us / duration.TotalMicroseconds, 0, 100);
        if (percent <= last) return;
        last = percent;
        report(percent);
    }
}
