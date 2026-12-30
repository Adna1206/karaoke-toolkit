using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Video;

namespace KaraokeToolkit.Core.Audio.Adjustment;

public enum AudioGainMode { Loudness, Peak, Offset }

public sealed record AudioGainOptions
{
    public AudioGainMode Mode { get; init; } = AudioGainMode.Loudness;
    public double TargetLufs { get; init; } = -16;
    public double PeakCeilingDbtp { get; init; } = -1;
    public double OffsetDb { get; init; }

    public void Validate()
    {
        if (!Enum.IsDefined(Mode)) throw new ArgumentException("Choose a gain mode.");
        if (!double.IsFinite(TargetLufs) || TargetLufs is < -70 or > -5)
            throw new ArgumentException("Loudness target must be between -70 and -5 LUFS.");
        if (!double.IsFinite(PeakCeilingDbtp) || PeakCeilingDbtp is < -30 or > 0)
            throw new ArgumentException("True peak must be between -30 and 0 dBTP.");
        if (!double.IsFinite(OffsetDb) || OffsetDb is < -60 or > 60)
            throw new ArgumentException("Gain adjustment must be between -60 and +60 dB.");
    }
}

public sealed record AudioKeyOptions
{
    public int Semitones { get; init; }

    public void Validate()
    {
        if (Semitones is < -12 or > 12) throw new ArgumentException("Choose between −12 and +12 semitones.");
    }
}

public sealed record AudioTempoOptions
{
    public decimal TempoPercent { get; init; } = 100;
    public decimal ToleranceMilliseconds { get; init; } = 20;
    public ConversionOptions? VideoFallback { get; init; }
    public bool AllowCatchUp { get; init; }
    public decimal MaximumDelayMilliseconds { get; init; } = 100;

    public void Validate()
    {
        if (VideoFallback != null) VideoOptions.Validate(VideoFallback);
        if (TempoPercent is < 50 or > 200 || decimal.Round(TempoPercent, 1) != TempoPercent)
            throw new ArgumentException("Choose a tempo between 50% and 200% in steps of 0.1%.");
        if (ToleranceMilliseconds is < 0 or > 1000 || MaximumDelayMilliseconds is < 0 or > 1000)
            throw new ArgumentException("Choose timing limits between 0 and 1000 ms.");
        if (AllowCatchUp && MaximumDelayMilliseconds < ToleranceMilliseconds)
            throw new ArgumentException("The maximum catch-up delay must be at least the sync tolerance.");
    }
}
