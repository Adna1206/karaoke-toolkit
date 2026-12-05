using System.Buffers.Binary;
using KaraokeToolkit.Core.Audio;
using KaraokeToolkit.Core.Audio.Adjustment;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Video;
using KaraokeToolkit.App.Features.Main;

namespace KaraokeToolkit.Tests.Video;

public class VideoKeyTests
{
    [Theory]
    [InlineData(".mp4", true)]
    [InlineData(".avi", false)]
    public async Task ChangesPitchAndCopiesThePictureAtTheOriginalTiming(string extension, bool subtitles)
    {
        string source = await VideoTempoTests.MakeVideoAsync(extension, subtitles, subtitles ? 240 : 0);
        byte[] original = File.ReadAllBytes(source);
        string folder = TestMediaFixture.NewFolder();
        var desktop = new MainViewModel(Path.Combine(folder, "settings.xml"));
        Assert.Contains(extension, desktop.Operations.Single(operation => operation.IsAudioKey).SourceFileExtensions!);
        Assert.DoesNotContain(extension, desktop.Operations.Single(operation => operation.IsAudioGain).SourceFileExtensions!);
        var request = new OperationRequest(OperationId.ChangeAudioKey, [source])
        {
            OutputFolder = folder, AudioKey = new() { Semitones = 2 }
        };
        var row = Assert.Single((await new OperationPlanner().PlanAsync(request)).AudioKeyPreview!);
        Assert.True(row.Status == AudioGainStatus.Ready, row.Message);
        string destination = Path.Combine(folder, Path.GetFileNameWithoutExtension(source) + " (Key +2 st)" + extension);
        Assert.Equal(destination, row.Output);
        Assert.Null(row.GraphicsOutput);
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var service = new OperationExecutionService(store);
        ExecutionResult execution;
        if (extension == ".avi")
        {
            var interrupt = new SynchronousProgress<ConversionProgress>(value =>
            {
                if (value.ActivityLabel == "Processing") throw new IOException("Interrupted.");
            });
            await Assert.ThrowsAsync<IOException>(() => service.ExecuteAsync(request, interrupt));
            var job = Assert.Single(store.Find());
            Assert.Equal(OperationId.ChangeAudioKey, job.OperationId);
            execution = await service.ResumeAsync(job.JournalPath);
        }
        else execution = await service.ExecuteAsync(request);
        var result = Assert.Single(execution.Report.Entries);
        Assert.True(result.Status == "Succeeded", result.Message);
        Assert.Equal(destination, Assert.Single(result.Outputs));
        Assert.Equal(original, File.ReadAllBytes(source));

        async Task<string[]> StreamPackets(string path, string stream)
        {
            string file = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".txt");
            await VideoTempoTests.RunAsync(folder, ["-v", "error", "-i", path, "-map", stream, "-c", "copy", "-f", "framehash", file]);
            return File.ReadAllLines(file).Where(line => !line.StartsWith('#')).ToArray();
        }
        Assert.Equal(await StreamPackets(source, "0:v:0"), await StreamPackets(destination, "0:v:0"));
        if (subtitles) Assert.Equal(await StreamPackets(source, "0:s:0"), await StreamPackets(destination, "0:s:0"));

        var before = await VideoTempoMedia.ProbeAsync(source, default);
        var after = await VideoTempoMedia.ProbeAsync(destination, default);
        Assert.InRange((after.Duration - before.Duration).TotalSeconds, -0.055, 0.055);
        static double Offset(MediaInfo info) => info.PrimaryAudioStream!.StartSeconds - info.PrimaryVideoStream!.StartSeconds;
        Assert.InRange(Offset(after) - Offset(before), -0.055, 0.055);

        string pcm = Path.Combine(folder, "adjusted.pcm");
        await AudioDecoderService.DecodeAsync(destination, pcm, default);
        byte[] samples = File.ReadAllBytes(pcm);
        const int rate = 44100;
        short Sample(int frame) => BinaryPrimitives.ReadInt16LittleEndian(samples.AsSpan(frame * 4, 2));
        int onset = Enumerable.Range((int)(3.0 * rate), (int)(0.4 * rate))
            .First(frame => Math.Abs((int)Sample(frame)) > 2000);
        Assert.InRange(onset / (double)rate, 3.13, 3.27);
        int cycles = Enumerable.Range((int)(3.35 * rate), rate / 4)
            .Count(frame => Sample(frame - 1) <= 0 && Sample(frame) > 0);
        Assert.InRange(cycles * 4, 488, 500);
    }
}
