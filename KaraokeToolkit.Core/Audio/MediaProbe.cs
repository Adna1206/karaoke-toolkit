using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using FFMpegCore;

namespace KaraokeToolkit.Core.Audio;

internal sealed record MediaStreamInfo(string CodecName, int SampleRateHz, int Channels, long BitRate, int Width, int Height)
{
    internal double StartSeconds { get; init; }
    internal double DurationSeconds { get; init; }
    internal double FrameRate { get; init; }
}
internal sealed record MediaInfo(TimeSpan Duration, MediaStreamInfo? PrimaryAudioStream, MediaStreamInfo? PrimaryVideoStream, string Format)
{
    internal int StreamCount { get; init; }
    internal int AudioStreamCount { get; init; }
    internal int SubtitleCount { get; init; }
    internal bool HasChapters { get; init; }
    internal bool HasClosedCaptions { get; init; }
    internal bool HasAttachedPicture { get; init; }
}

internal static class MediaProbe
{
    internal static async Task<MediaInfo> AnalyseAsync(string path, FFOptions options, CancellationToken token = default)
    {
        const int attempts = 2;
        for (int attempt = 1; ; attempt++)
        {
            string output = await ReadProbeOutputAsync(path, options, token);
            token.ThrowIfCancellationRequested();
            try
            {
                using var json = JsonDocument.Parse(output);
                return ReadMediaInfo(json.RootElement);
            }
            catch (JsonException) when (attempt < attempts)
            {
                // FFprobe can exit successfully with incomplete JSON. Retry the read-only probe once.
            }
            catch (JsonException error)
            {
                throw new InvalidDataException($"FFprobe returned invalid JSON for '{Path.GetFileName(path)}' after {attempts} attempts.", error);
            }
        }
    }

    private static async Task<string> ReadProbeOutputAsync(string path, FFOptions options, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string executable = Path.Combine(options.BinaryFolder, OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe");
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = options.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string arg in new[] { "-v", "error", "-protocol_whitelist", "file,pipe", "-of", "json",
            "-show_entries", "format=duration,format_name:stream=codec_type,codec_name,sample_rate,channels,bit_rate,width,height,start_time,duration,avg_frame_rate,closed_captions:stream_disposition=attached_pic:chapter=id",
            "-i", FFmpegRuntime.LocalPath(path) })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("Could not start bundled FFprobe.");
        using var registration = token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { } // The process exited before it could be killed.
            catch (System.ComponentModel.Win32Exception) { } // Cancellation still ends the wait if termination fails.
        });
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(token);
        await Task.WhenAll(stdout, stderr).WaitAsync(token);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
        {
            string error = (await stderr).Trim();
            throw new InvalidDataException($"FFprobe failed for '{Path.GetFileName(path)}' (exit {process.ExitCode}): {error[..Math.Min(error.Length, 1200)]}");
        }

        return await stdout;
    }

    private static MediaInfo ReadMediaInfo(JsonElement root)
    {
        double seconds = root.TryGetProperty("format", out var format) &&
            double.TryParse(Text(format, "duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out double duration)
            ? duration : 0;
        var length = double.IsFinite(seconds) && seconds > 0 && seconds < TimeSpan.MaxValue.TotalSeconds
            ? TimeSpan.FromSeconds(seconds) : TimeSpan.Zero;
        MediaStreamInfo? audio = null, video = null;
        int streamCount = 0, audioCount = 0, subtitleCount = 0;
        bool captions = false, attachedPicture = false;
        if (root.TryGetProperty("streams", out var streams))
            foreach (var stream in streams.EnumerateArray())
            {
                streamCount++;
                string type = Text(stream, "codec_type");
                if (type == "audio")
                {
                    audioCount++;
                    audio ??= ReadStream(stream);
                }
                else if (type == "subtitle") subtitleCount++;
                else if (type == "video")
                {
                    captions |= Number(stream, "closed_captions") != 0;
                    attachedPicture |= stream.TryGetProperty("disposition", out var disposition) && Number(disposition, "attached_pic") != 0;
                    video ??= ReadStream(stream);
                }
            }
        return new(length, audio, video, format.ValueKind == JsonValueKind.Object ? Text(format, "format_name") : "")
        {
            StreamCount = streamCount, AudioStreamCount = audioCount, SubtitleCount = subtitleCount,
            HasClosedCaptions = captions, HasAttachedPicture = attachedPicture,
            HasChapters = root.TryGetProperty("chapters", out var chapters) && chapters.GetArrayLength() > 0
        };
    }

    private static MediaStreamInfo ReadStream(JsonElement stream) => new(
        Text(stream, "codec_name"), (int)Number(stream, "sample_rate"), (int)Number(stream, "channels"),
        Number(stream, "bit_rate"), (int)Number(stream, "width"), (int)Number(stream, "height"))
    {
        StartSeconds = Ratio(Text(stream, "start_time")),
        DurationSeconds = Ratio(Text(stream, "duration")),
        FrameRate = Ratio(Text(stream, "avg_frame_rate"))
    };

    private static double Ratio(string text)
    {
        int slash = text.IndexOf('/');
        ReadOnlySpan<char> numerator = slash < 0 ? text.AsSpan() : text.AsSpan(0, slash);
        if (!double.TryParse(numerator, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) return 0;
        if (slash >= 0)
        {
            if (!double.TryParse(text.AsSpan(slash + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double denominator) ||
                denominator == 0) return 0;
            value /= denominator;
        }
        return double.IsFinite(value) ? value : 0;
    }

    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) ? value.ToString() : "";

    private static long Number(JsonElement item, string name) =>
        long.TryParse(Text(item, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) ? value : 0;
}
