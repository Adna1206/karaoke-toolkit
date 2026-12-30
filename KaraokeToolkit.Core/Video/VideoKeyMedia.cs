using System.Globalization;
using KaraokeToolkit.Core.Audio;
using KaraokeToolkit.Core.Audio.Adjustment;

namespace KaraokeToolkit.Core.Video;

internal static class VideoKeyMedia
{
    internal static async Task<MediaInfo> ReadAsync(string path, CancellationToken token)
    {
        var info = await VideoTempoMedia.ProbeAsync(path, token);
        bool avi = IsAvi(path);
        if (!info.Format.Split(',').Contains(avi ? "avi" : "mp4", StringComparer.Ordinal))
            throw new InvalidDataException("The detected video container does not match the file extension.");
        if (info.AudioStreamCount != 1 || info.PrimaryAudioStream is not { SampleRateHz: > 0, Channels: > 0 } audio)
            throw new InvalidDataException("Video key change requires one audio stream.");
        if (info.PrimaryVideoStream is not { Width: > 0, Height: > 0 } || info.HasAttachedPicture || info.Duration <= TimeSpan.Zero)
            throw new InvalidDataException("Video key change requires a picture stream and a usable duration.");
        if (avi && audio.Channels > 2)
            throw new NotSupportedException("AVI key change supports mono or stereo audio.");
        return info;
    }

    internal static async Task EncodeAsync(string input, string output, MediaInfo source, AudioGainMeasurement measured,
        int semitones, CancellationToken token, Action<int>? progress = null)
    {
        string folder = Path.GetDirectoryName(output)!;
        var options = FFmpegRuntime.Options(folder);
        string executable = Path.Combine(options.BinaryFolder, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
        bool avi = IsAvi(output);
        var audio = source.PrimaryAudioStream!;
        var video = source.PrimaryVideoStream!;
        int bitrate = VideoEncoderService.SelectAudioBitrateKbps(audio.CodecName, audio.BitRate / 1000.0, 192);
        var arguments = new List<string>
        {
            "-nostdin", "-hide_banner", "-loglevel", "error", "-xerror", "-n",
            "-copyts", "-start_at_zero", "-protocol_whitelist", "file,pipe", "-i", FFmpegRuntime.LocalPath(input),
            "-map", "0", "-map_metadata", "0", "-map_chapters", "0", "-c", "copy",
            "-filter:a:0", AudioGainMedia.KeyFilter(semitones, audio.SampleRateHz, measured.Samples, preserveStart: true),
            "-c:a:0", avi ? "libmp3lame" : "aac", "-b:a:0", bitrate.ToString(CultureInfo.InvariantCulture) + "k",
            "-ar:a:0", audio.SampleRateHz.ToString(CultureInfo.InvariantCulture)
        };
        // Keep AVI picture timestamps from shifting to accommodate MP3 encoder priming.
        if (avi) arguments.AddRange(["-avoid_negative_ts", "disabled"]);
        else arguments.AddRange(["-movflags", "+faststart"]);
        arguments.Add(FFmpegRuntime.LocalPath(output));
        await VideoEncoderService.RunAsync(executable, arguments, folder, token,
            progress: progress == null ? null : new(source.Duration, progress));

        var result = await ReadAsync(output, token);
        var writtenAudio = result.PrimaryAudioStream!;
        var writtenVideo = result.PrimaryVideoStream!;
        if (result.StreamCount != source.StreamCount || result.SubtitleCount != source.SubtitleCount ||
            result.HasChapters != source.HasChapters || result.HasClosedCaptions != source.HasClosedCaptions ||
            writtenVideo.CodecName != video.CodecName || writtenVideo.Width != video.Width || writtenVideo.Height != video.Height ||
            writtenAudio.SampleRateHz != audio.SampleRateHz || writtenAudio.Channels != audio.Channels)
            throw new InvalidDataException("The video output did not retain the source streams and audio layout.");
        double audioAllowance = 2304.0 / audio.SampleRateHz;
        double frameAllowance = video.FrameRate > 0 ? 1 / video.FrameRate : 0.04;
        var actual = await AudioGainMedia.MeasureLengthAsync(output, audio.SampleRateHz, token);
        if (actual.HasSignal != true || Math.Abs(actual.Samples - measured.Samples) > 2304)
            throw new InvalidDataException("The shifted audio signal or duration could not be verified.");
        if (Math.Abs((writtenAudio.StartSeconds - writtenVideo.StartSeconds) -
                     (audio.StartSeconds - video.StartSeconds)) > frameAllowance + audioAllowance ||
            video.DurationSeconds > 0 && writtenVideo.DurationSeconds > 0 &&
                Math.Abs(writtenVideo.DurationSeconds - video.DurationSeconds) > frameAllowance ||
            Math.Abs((result.Duration - source.Duration).TotalSeconds) > frameAllowance + audioAllowance)
            throw new InvalidDataException("The video duration or audio and picture alignment could not be verified.");
    }

    private static bool IsAvi(string path) => Path.GetExtension(path).Equals(".avi", StringComparison.OrdinalIgnoreCase);
}
