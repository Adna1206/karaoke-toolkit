using System.Globalization;
using KaraokeToolkit.Core.Audio;
using KaraokeToolkit.Core.Audio.Adjustment;

namespace KaraokeToolkit.Core.Video;

internal static class VideoTempoMedia
{
    internal static IReadOnlyList<string> Extensions { get; } = Array.AsReadOnly<string>([".mp4", ".avi"]);
    internal static bool IsSupportedPath(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    internal static string? Issue(MediaInfo info, string path)
    {
        if (info.SubtitleCount > 0)
            return $"Contains {info.SubtitleCount} separate subtitle {(info.SubtitleCount == 1 ? "track" : "tracks")}. Review before retiming.";
        if (info.HasClosedCaptions) return "Contains closed captions that require separate retiming.";
        if (info.HasChapters) return "Contains chapters that require separate retiming.";
        if (info.StreamCount != 2 || info.HasAttachedPicture ||
            info.PrimaryVideoStream is not { FrameRate: > 0, Width: > 0, Height: > 0 } ||
            info.PrimaryAudioStream is not { SampleRateHz: > 0, Channels: > 0 })
            return "Video tempo requires one picture stream and one audio stream.";
        if (info.Duration <= TimeSpan.Zero || info.Duration.Ticks > TimeSpan.MaxValue.Ticks / 2)
            return "Video has no usable duration.";
        bool avi = IsAvi(path);
        if (!info.Format.Split(',').Contains(avi ? "avi" : "mp4", StringComparer.Ordinal))
            return "The detected video container does not match the file extension.";
        if (avi && info.PrimaryAudioStream.Channels > 2)
            return "AVI tempo output supports mono or stereo audio.";
        return null;
    }

    internal static Task<MediaInfo> ProbeAsync(string path, CancellationToken token) =>
        MediaProbe.AnalyseAsync(path, FFmpegRuntime.Options(Path.GetDirectoryName(path)!), token);

    internal static async Task EncodeAsync(string input, string output, MediaInfo source, TimeSpan expected,
        decimal tempoPercent, CancellationToken token, Action<int>? progress = null)
    {
        string folder = Path.GetDirectoryName(output)!;
        var options = FFmpegRuntime.Options(folder);
        string executable = Path.Combine(options.BinaryFolder, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
        bool avi = IsAvi(output);
        var audio = source.PrimaryAudioStream!;
        var video = source.PrimaryVideoStream!;
        string videoEncoder = avi ? "mpeg4" : await VideoEncoderService.ChooseH264Async(executable, token);
        int audioBitrate = VideoEncoderService.SelectAudioBitrateKbps(audio.CodecName, audio.BitRate / 1000.0, 192);
        // Materialize timestamp gaps before counting or stretching samples. Keep the initial offset separate.
        const string timeline = "aresample=async=1:min_hard_comp=0.001";
        var decoded = await AudioGainMedia.MeasureLengthAsync(input, audio.SampleRateHz, token, timeline);
        long samples = AudioGainMedia.TempoSampleCount(decoded.Samples, tempoPercent);
        string speed = (tempoPercent / 100m).ToString("0.###", CultureInfo.InvariantCulture);
        // AVI requires a fixed cadence. MP4 can retain individual frame timestamps.
        double fps = Math.Round(video.FrameRate * (double)tempoPercent / 100, 3);
        if (fps <= 0) throw new InvalidDataException("Video has no usable frame rate.");
        string rate = fps.ToString("0.###", CultureInfo.InvariantCulture);
        string cadence = avi ? $",fps={rate}" : "";
        string bitrate = Math.Clamp(video.BitRate / 1000, 1500, 30000).ToString(CultureInfo.InvariantCulture) + "k";
        var arguments = new List<string>
        {
            "-nostdin", "-hide_banner", "-loglevel", "error", "-xerror", "-n",
            "-copyts", "-start_at_zero", "-protocol_whitelist", "file,pipe", "-i", FFmpegRuntime.LocalPath(input),
            "-map", "0:v:0", "-map", "0:a:0", "-map_metadata", "0",
            "-vf", $"settb=AVTB,setpts=PTS/{speed}{cadence},pad=ceil(iw/2)*2:ceil(ih/2)*2",
            "-af", $"{timeline},atempo={speed},apad=whole_len={samples},atrim=end_sample={samples},asetpts=N/SR/TB+STARTPTS/{speed}",
            "-c:v", videoEncoder, "-b:v", bitrate, "-pix_fmt", "yuv420p", "-bf:v", "0",
            "-c:a", avi ? "libmp3lame" : "aac", "-b:a", audioBitrate.ToString(CultureInfo.InvariantCulture) + "k"
        };
        // Avoid inserting leading AVI frames to compensate for the MP3 encoder's priming timestamp.
        if (avi) arguments.AddRange(["-avoid_negative_ts", "disabled"]);
        // setpts scales presentation times. Scale packet duration too for the final frame.
        else arguments.AddRange(["-fps_mode:v", "passthrough", "-enc_time_base:v", "1:60000",
            "-bsf:v", $"setts=duration=round(DURATION/{speed})", "-movflags", "+faststart"]);
        arguments.Add(FFmpegRuntime.LocalPath(output));
        await VideoEncoderService.RunAsync(executable, arguments, folder, token,
            progress: progress == null ? null : new(expected, progress));

        var result = await ProbeAsync(output, token);
        if (Issue(result, output) is { } issue) throw new InvalidDataException("Invalid retimed video. " + issue);
        var writtenAudio = result.PrimaryAudioStream!;
        var writtenVideo = result.PrimaryVideoStream!;
        double scale = 100.0 / (double)tempoPercent;
        double frameAllowance = 1 / fps;
        double audioAllowance = 2304.0 / writtenAudio.SampleRateHz;
        var actual = await AudioGainMedia.MeasureLengthAsync(output, writtenAudio.SampleRateHz, token);
        if (Math.Abs(actual.DurationUs / 1_000_000.0 - decoded.DurationUs / 1_000_000.0 * scale) > audioAllowance ||
            decoded.HasSignal == true && actual.HasSignal != true)
            throw new InvalidDataException("The retimed audio signal or duration could not be verified.");
        if (Math.Abs((writtenAudio.StartSeconds - writtenVideo.StartSeconds) -
                (audio.StartSeconds - video.StartSeconds) * scale) > frameAllowance + audioAllowance ||
            video.DurationSeconds > 0 && writtenVideo.DurationSeconds > 0 &&
                Math.Abs(writtenVideo.DurationSeconds - video.DurationSeconds * scale) > 2 * frameAllowance ||
            Math.Abs((result.Duration - expected).TotalSeconds) > 2 * frameAllowance + audioAllowance)
            throw new InvalidDataException("The retimed video duration or audio and picture alignment could not be verified.");
    }

    private static bool IsAvi(string path) => Path.GetExtension(path).Equals(".avi", StringComparison.OrdinalIgnoreCase);
}
