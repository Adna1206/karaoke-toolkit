using System.Buffers.Binary;
using System.Globalization;
using KaraokeToolkit.Core.Audio;
using KaraokeToolkit.Core.Audio.Adjustment;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Video;
using KaraokeToolkit.Tests.Audio;

namespace KaraokeToolkit.Tests.Video;

public class VideoTempoTests
{
    [Theory]
    [InlineData(".mp4", 125, 0)]
    [InlineData(".mp4", 75, 240)]
    [InlineData(".avi", 75, 0)]
    [InlineData(".avi", 125, 0)]
    public async Task AppliesTheSameTempoToPictureAndAudioAndKeepsPitch(string extension, int tempo, int audioDelayMs)
    {
        string source = await MakeVideoAsync(extension, audioDelayMs: audioDelayMs);
        byte[] original = File.ReadAllBytes(source);
        string output = TestMediaFixture.NewFolder();
        var service = new AudioGainService(new RecoveryStore(TestMediaFixture.NewFolder()));
        var scan = await service.ScanVideoTempoAsync([source], false);
        var plan = await service.PlanVideoTempoAsync(scan, tempo, output, OverwritePolicy.Fail);
        var row = Assert.Single(plan.Rows);
        Assert.Equal(AudioGainStatus.Ready, row.Status);
        Assert.Equal(tempo, row.TempoPercent);
        Assert.Equal(AudioGainService.ScaleVideoDuration(row.SourceDuration!.Value, tempo), row.OutputDuration);
        Assert.Empty(Directory.EnumerateFileSystemEntries(output));

        var result = Assert.Single((await service.ApplyAsync(plan)).Files);
        Assert.True(result.Status == ConversionStatus.Succeeded, result.Message);
        string adjusted = Assert.Single(result.Outputs);
        Assert.Equal(Path.Combine(output, FormattableString.Invariant($"ABC-001 (Tempo {tempo}%){extension}")), adjusted);
        Assert.Equal(row.Output, adjusted);
        Assert.Equal(original, File.ReadAllBytes(source));
        double factor = tempo / 100.0;
        Assert.True(await FrameLuminanceAsync(adjusted, 3.2 / factor - 0.10) < 40);
        Assert.True(await FrameLuminanceAsync(adjusted, 3.2 / factor + 0.10) > 210);

        string pcm = Path.Combine(output, "decoded.pcm");
        await AudioDecoderService.DecodeAsync(adjusted, pcm, default);
        byte[] audio = File.ReadAllBytes(pcm);
        const int rate = 44100;
        short Sample(int frame) => BinaryPrimitives.ReadInt16LittleEndian(audio.AsSpan(frame * 4, 2));
        // DecodeAsync reads the audio stream itself. Container-level start offset is verified below.
        int onset = Enumerable.Range((int)((3.2 / factor - 0.15) * rate), (int)(0.3 * rate))
            .First(frame => Math.Abs((int)Sample(frame)) > 2000);
        Assert.InRange(onset / (double)rate, 3.2 / factor - 0.065, 3.2 / factor + 0.065);
        int start = (int)((3.2 / factor + 0.12) * rate);
        int cycles = Enumerable.Range(start, rate / 4).Count(frame => Sample(frame - 1) <= 0 && Sample(frame) > 0);
        Assert.InRange(cycles * 4, 436, 444);
        var media = await VideoTempoMedia.ProbeAsync(adjusted, default);
        if (audioDelayMs != 0)
        {
            var sourceMedia = await VideoTempoMedia.ProbeAsync(source, default);
            double scaledStart = (sourceMedia.PrimaryAudioStream!.StartSeconds - sourceMedia.PrimaryVideoStream!.StartSeconds) / factor;
            double actualStart = media.PrimaryAudioStream!.StartSeconds - media.PrimaryVideoStream!.StartSeconds;
            Assert.InRange(actualStart, scaledStart - 0.04, scaledStart + 0.04);
            double idealCue = (3.2 + audioDelayMs / 1000.0) / factor;
            Assert.InRange(onset / (double)rate + actualStart, idealCue - 0.055, idealCue + 0.055);
        }
    }

    [Fact]
    public async Task DesktopPreviewBlocksSeparateSubtitlesAndPreparesTheApprovedVideo()
    {
        string ready = await MakeVideoAsync(".mp4");
        string captioned = await MakeVideoAsync(".mp4", subtitles: true);
        string output = TestMediaFixture.NewFolder();
        var preview = new KaraokeToolkit.App.Features.AudioTempo.AudioTempoViewModel([ready, captioned], false, output, video: true)
        { TempoText = "125" };
        Assert.Equal("Change Tempo for Video", preview.Title);
        await preview.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.True(preview.HasIssues);
        var blocked = Assert.Single(preview.Issues);
        Assert.Equal(captioned, blocked.Row.Source);
        Assert.Equal(AudioGainStatus.Blocked, blocked.Row.Status);
        Assert.Null(blocked.Approval);
        Assert.Contains("separate subtitle track", blocked.Row.Message);
        var selected = Assert.Single(preview.Rows, row => row.Row.Source == ready);
        Assert.Equal("100%", selected.Current);
        Assert.Equal("125%", selected.Target);
        Assert.NotEqual(selected.CurrentDuration, selected.EstimatedDuration);
        var plan = Assert.IsType<AudioGainPlan>(preview.BuildPlan());
        Assert.Equal(OperationId.ChangeVideoTempo, plan.Operation);
        Assert.Contains(plan.Rows, row => row.Status == AudioGainStatus.Ready);
    }

    [Fact]
    public async Task ResumesTheApprovedVideoFromTheDesktopRecoveryStore()
    {
        string source = await MakeVideoAsync(".avi");
        string output = TestMediaFixture.NewFolder();
        var recovery = new RecoveryStore(TestMediaFixture.NewFolder());
        var service = new AudioGainService(recovery);
        var scan = await service.ScanVideoTempoAsync([source], false);
        var plan = await service.PlanVideoTempoAsync(scan, 117.5m, output, OverwritePolicy.Fail);
        var interrupt = new SynchronousProgress<ConversionProgress>(progress =>
        {
            if (progress.ActivityLabel == "Processing") throw new IOException("Worker interrupted.");
        });
        await Assert.ThrowsAsync<IOException>(() => service.ApplyAsync(plan, interrupt));
        var job = Assert.Single(recovery.Find());
        Assert.Equal(OperationId.ChangeVideoTempo, job.OperationId);
        Assert.Equal("Change Tempo for Video", job.Action);
        var unattended = new OperationExecutionService(recovery);
        Assert.Empty(unattended.FindRecovery([output]));
        await Assert.ThrowsAsync<NotSupportedException>(() => unattended.ResumeAsync(job.JournalPath));
        var result = Assert.Single((await service.ResumeAsync(job)).Files);
        Assert.True(result.Status == ConversionStatus.Succeeded, result.Message);
        Assert.Contains("117.5%", result.Message);
        Assert.Empty(recovery.Find());
    }

    internal static async Task<string> MakeVideoAsync(string extension, bool subtitles = false, int audioDelayMs = 0)
    {
        string folder = TestMediaFixture.NewFolder();
        string wav = Path.Combine(folder, "ABC Cue.wav"), video = Path.Combine(folder, subtitles ? "ABC-002.mp4" : "ABC-001" + extension);
        AudioKeyTests.WriteCueTrack(wav);
        var arguments = new List<string>
        {
            "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i",
            "color=black:size=96x64:rate=25:duration=8,drawbox=w=iw:h=ih:color=white:t=fill:enable='gte(t,3.2)'",
            "-itsoffset", (audioDelayMs / 1000.0).ToString(CultureInfo.InvariantCulture), "-i", wav
        };
        if (subtitles)
        {
            string captions = Path.Combine(folder, "captions.srt");
            await File.WriteAllTextAsync(captions, "1\n00:00:01,000 --> 00:00:02,000\nSeparate lyrics\n");
            arguments.AddRange(["-i", captions, "-c:s", "mov_text"]);
        }
        arguments.AddRange(["-c:v", "mpeg4", "-bf", "0", "-c:a", extension == ".avi" ? "libmp3lame" : "aac", video]);
        await RunAsync(folder, arguments);
        return video;
    }

    private static async Task<double> FrameLuminanceAsync(string path, double time)
    {
        string folder = Path.GetDirectoryName(path)!;
        string frame = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".raw");
        await RunAsync(folder,
            ["-nostdin", "-loglevel", "error", "-ss", time.ToString("0.000", CultureInfo.InvariantCulture), "-i", path,
             "-map", "0:v:0", "-frames:v", "1", "-pix_fmt", "gray", "-f", "rawvideo", frame]);
        return (await File.ReadAllBytesAsync(frame)).Average(value => (double)value);
    }

    internal static Task<string> RunAsync(string folder, IEnumerable<string> arguments) => VideoEncoderService.RunAsync(
        Path.Combine(FFmpegRuntime.Options(folder).BinaryFolder, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg"),
        arguments, folder, TestContext.Current.CancellationToken);
}
