using System.Text.Json.Serialization;
using FFMpegCore;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace KaraokeToolkit.Core.Audio.Adjustment;

internal sealed record AudioGainMeasurement(double? Lufs, double? PeakDbtp, long DurationUs, long Samples = 0)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? HasSignal { get; init; }
}

internal static class AudioGainMedia
{
    internal static async Task<AudioGainMeasurement> MeasureAsync(string path, CancellationToken token)
    {
        var (output, log) = await RunAsync(path, null,
            "-af asetpts=N/SR/TB,astats=measure_perchannel=none:measure_overall=Number_of_samples,loudnorm=print_format=json -progress pipe:1", token);
        int start = log.LastIndexOf('{'), end = log.LastIndexOf('}');
        if (start < 0 || end < start) throw new InvalidDataException("FFmpeg returned no loudness measurement.");
        try
        {
            using var json = JsonDocument.Parse(log[start..(end + 1)]);
            double? Read(string name) => double.TryParse(json.RootElement.GetProperty(name).GetString(),
                NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;
            long duration = output.Split('\n').Where(line => line.StartsWith("out_time_us=", StringComparison.Ordinal))
                .Select(line => long.TryParse(line.AsSpan(12).Trim(), CultureInfo.InvariantCulture, out long value) ? value : 0)
                .LastOrDefault();
            if (duration <= 0) throw new InvalidDataException("Input contains no decodable audio.");
            return new(Read("input_i"), Read("input_tp"), duration, ReadSampleCount(log));
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("FFmpeg returned invalid loudness measurements.", error);
        }
    }

    private static ReadOnlySpan<char> LastStatistic(string log, string label)
    {
        int start = log.LastIndexOf(label, StringComparison.Ordinal);
        if (start < 0) return default;
        var tail = log.AsSpan(start + label.Length).TrimStart();
        int newline = tail.IndexOfAny('\r', '\n');
        return newline < 0 ? tail : tail[..newline];
    }

    private static long ReadSampleCount(string log) => long.TryParse(LastStatistic(log, "Number of samples:"),
        NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out long samples) ? samples : 0;

    internal static async Task<AudioGainMeasurement> MeasureLengthAsync(string path, int sampleRate, CancellationToken token,
        string? inputFilter = null)
    {
        string prefix = inputFilter == null ? "" : inputFilter + ",";
        var (_, log) = await RunAsync(path, null,
            $"-af {prefix}astats=measure_perchannel=none:measure_overall=Number_of_samples+Peak_level", token);
        long samples = ReadSampleCount(log);
        if (samples <= 0) throw new InvalidDataException("Could not measure the decoded audio sample count.");
        var peak = LastStatistic(log, "Peak level dB:");
        if (peak.IsEmpty) throw new InvalidDataException("Could not verify the decoded audio signal.");
        bool hasSignal = !peak.Equals("-inf", StringComparison.OrdinalIgnoreCase);
        return new(null, null, (long)decimal.Round(samples * 1_000_000m / sampleRate), samples) { HasSignal = hasSignal };
    }

    internal static async Task<(MediaStreamInfo Audio, string Encoder)> GetEncodingAsync(string input, CancellationToken token,
        bool verifyContainer = false)
    {
        var info = await ProbeAsync(input, token);
        var audio = info.PrimaryAudioStream ?? throw new InvalidDataException("Input contains no audio stream.");
        if (audio.SampleRateHz <= 0 || audio.Channels <= 0)
            throw new InvalidDataException("Input has an invalid sample rate or channel count.");
        string extension = Path.GetExtension(input).ToLowerInvariant();
        if (verifyContainer)
        {
            string container = extension switch { ".m4a" => "m4a", ".wma" => "asf", _ => extension.TrimStart('.') };
            if (!info.Format.Split(',').Contains(container, StringComparer.Ordinal))
                throw new NotSupportedException($"The detected {info.Format} container cannot be retained in a {extension} output.");
        }
        string encoder = extension switch
        {
            ".mp3" when audio.CodecName == "mp3" => "libmp3lame",
            ".aac" or ".m4a" when audio.CodecName == "aac" => "aac",
            ".m4a" when audio.CodecName == "alac" => "alac",
            ".flac" when audio.CodecName == "flac" => "flac",
            ".ogg" when audio.CodecName == "vorbis" => "libvorbis",
            ".wma" when audio.CodecName is "wmav1" or "wmav2" => audio.CodecName,
            ".wav" when audio.CodecName is "pcm_u8" or "pcm_s16le" or "pcm_s24le" or "pcm_s32le"
                or "pcm_f32le" or "pcm_f64le" => audio.CodecName,
            _ => throw new NotSupportedException($"The {audio.CodecName} codec is unsupported for {extension} output.")
        };
        return (audio, encoder);
    }

    internal static async Task EncodeAsync(string input, string output, double gain, CancellationToken token,
        int? semitones = null, long sourceSamples = 0, decimal? tempoPercent = null, Action<int>? progress = null)
    {
        var (audio, encoder) = await GetEncodingAsync(input, token, verifyContainer: tempoPercent.HasValue);
        string extension = Path.GetExtension(input).ToLowerInvariant();
        string filter = FormattableString.Invariant($"volume={gain:0.########}dB:precision=double");
        if (semitones is int shift)
            filter = KeyFilter(shift, audio.SampleRateHz, sourceSamples);
        else if (tempoPercent is decimal tempo)
        {
            long target = TempoSampleCount(sourceSamples, tempo);
            filter = FormattableString.Invariant($"atempo={tempo / 100m:0.###},astats=measure_perchannel=none:measure_overall=Number_of_samples,apad=whole_len={target},atrim=end_sample={target},asetpts=N/SR/TB");
        }
        var arguments = new List<string>
        {
            "-af", filter, "-c:a", encoder,
            "-ar", audio.SampleRateHz.ToString(CultureInfo.InvariantCulture), "-ac", audio.Channels.ToString(CultureInfo.InvariantCulture),
            "-map_metadata", "0"
        };
        if (extension is ".mp3" or ".m4a" or ".flac")
            arguments.AddRange(["-map", "0:v:disp:attached_pic?", "-c:v", "copy", "-disposition:v", "attached_pic"]);
        if (encoder is "libmp3lame" or "aac" or "libvorbis" or "wmav1" or "wmav2")
        {
            // Use a consistent quality setting where the source bitrate is unknown.
            long bitrate = audio.BitRate > 0 ? audio.BitRate : 96000L * audio.Channels;
            arguments.AddRange(["-b:a", bitrate.ToString(CultureInfo.InvariantCulture)]);
        }
        if (encoder == "flac")
            arguments.AddRange(["-sample_fmt", "s32"]);
        var duration = TimeSpan.FromSeconds(TempoSampleCount(sourceSamples, tempoPercent ?? 100) / (double)audio.SampleRateHz);
        var (_, log) = await RunAsync(input, output, string.Join(' ', arguments), token,
            progress == null ? null : new FFmpegProgress(duration, progress));
        if (tempoPercent is decimal percent)
        {
            // Inspect the atempo samples before padding. A very short input may yield no audio.
            long produced = ReadSampleCount(log);
            if (produced <= 0 || Math.Abs(produced - TempoSampleCount(sourceSamples, percent)) > 0.08 * audio.SampleRateHz)
                throw new InvalidDataException("The tempo filter produced too little audio or exceeded 80 ms of tail correction.");
        }
        var encoded = await ProbeAsync(output, token);
        if (encoded.PrimaryAudioStream is not { } actual || actual.SampleRateHz != audio.SampleRateHz ||
            actual.Channels != audio.Channels || actual.CodecName != audio.CodecName)
            throw new InvalidDataException("Encoded audio changed codec, sample rate or channel count unexpectedly.");
    }

    internal static string KeyFilter(int shift, int rate, long samples, bool preserveStart = false)
    {
        int shiftedRate = (int)Math.Round(rate * Math.Pow(2, shift / 12.0));
        double inverseTempo = (double)rate / shiftedRate;
        // Trim or pad the tail to the decoded source length after restoring tempo.
        string filter = FormattableString.Invariant(
            $"aformat=sample_fmts=dbl,asetrate={shiftedRate},aresample={rate},atempo={inverseTempo:0.##########},apad=whole_len={samples},atrim=end_sample={samples},asetpts=N/SR/TB");
        return preserveStart ? filter + "+STARTPTS" : filter;
    }

    internal static long TempoSampleCount(long sourceSamples, decimal tempoPercent) =>
        (long)decimal.Round(sourceSamples * 100m / tempoPercent, MidpointRounding.AwayFromZero);

    private static async Task<MediaInfo> ProbeAsync(string path, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        try
        {
            return await MediaProbe.AnalyseAsync(path, FFmpegRuntime.Options(Path.GetDirectoryName(path)!), timeout.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("Audio probing exceeded 30 minutes.");
        }
    }

    private static async Task<(string Output, string Log)> RunAsync(string path, string? output, string arguments, CancellationToken token, FFmpegProgress? progress = null)
    {
        token.ThrowIfCancellationRequested();
        path = FFmpegRuntime.LocalPath(path);
        if (output != null) output = FFmpegRuntime.LocalPath(output);
        var options = FFmpegRuntime.Options(Path.GetDirectoryName(path)!);
        var stdout = new StringBuilder();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        try
        {
            var input = FFMpegArguments.FromFileInput(path, false, o => o.WithCustomArgument(
                "-hide_banner -nostdin -nostats -xerror -protocol_whitelist file,pipe -err_detect explode"));
            string outputArguments = "-map 0:a:0 " + arguments;
            if (progress != null) outputArguments += " " + FFmpegProgress.Arguments;
            var processor = output == null
                ? input.OutputToNull(o => o.WithCustomArgument(outputArguments))
                : input.OutputToFile(output, false, o => o.WithCustomArgument(outputArguments));
            var result = await processor.NotifyOnStandardOutput(line =>
                {
                    if (progress == null) stdout.AppendLine(line);
                    else progress.Read(line);
                })
                .CancellableThrough(timeout.Token, TimeSpan.Zero)
                .ProcessAsynchronously(throwOnError: false, ffOptions: options);
            timeout.Token.ThrowIfCancellationRequested();
            string log = string.Join('\n', result.StandardError).Trim();
            if (!result.Success)
                throw new InvalidDataException($"FFmpeg failed for '{Path.GetFileName(path)}': {log[Math.Max(0, log.Length - 1200)..]}");
            return (stdout.ToString(), log);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("FFmpeg audio gain processing exceeded 30 minutes.");
        }
    }
}
