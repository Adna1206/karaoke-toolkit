using System.Diagnostics;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Video;

namespace KaraokeToolkit.Core.Audio.Adjustment;

public sealed partial class AudioGainService
{
    public static IReadOnlyList<string> VideoTempoExtensions => VideoTempoMedia.Extensions;

    public async Task<AudioGainScan> ScanVideoTempoAsync(IReadOnlyList<string> inputs, bool recurse,
        IProgress<ConversionProgress>? progress = null, CancellationToken token = default)
    {
        var (selection, sources) = CollectInputs(inputs, recurse, VideoTempoMedia.IsSupportedPath, token);
        var items = new List<AudioGainItem>();
        var clock = Stopwatch.StartNew();
        Report(progress, clock, sources.Count, 0, "Reading video streams…");
        foreach (string source in sources.Order(InputSelection.Paths))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (!VideoTempoMedia.IsSupportedPath(source)) throw new NotSupportedException("Choose an MP4 or AVI video.");
                items.Add(await ScanVideoAsync(source, token));
            }
            catch (Exception error) when (IsItemError(error)) { items.Add(new(source, Error: error.Message)); }
            Report(progress, clock, sources.Count, items.Count, $"Read {items.Count} of {sources.Count} videos.");
        }
        return new(selection, items.ToArray());
    }

    private static async Task<AudioGainItem> ScanVideoAsync(string source, CancellationToken token)
    {
        string hash = await HashAsync(source, token);
        var info = await VideoTempoMedia.ProbeAsync(source, token);
        if (hash != await HashAsync(source, token)) throw new IOException("Video changed during the scan.");
        return new(source, hash, Error: VideoTempoMedia.Issue(info, source)) { VideoDuration = info.Duration };
    }

    public Task<AudioGainPlan> PlanVideoTempoAsync(AudioGainScan scan, decimal tempoPercent, string? outputFolder,
        OverwritePolicy policy, CancellationToken token = default, bool deleteOriginals = false) => Task.Run(async () =>
    {
        token.ThrowIfCancellationRequested();
        var options = new AudioTempoOptions { TempoPercent = tempoPercent };
        options.Validate();
        string folder = CheckOutputFolder(scan, outputFolder, policy, true, deleteOriginals);
        string suffix = AudioAdjustmentNames.Suffix(null, options);
        var items = scan.Items.ToArray();
        var rows = items.Select(item => VideoTempoRow(item, tempoPercent, OutputFolder(item, outputFolder, folder), suffix)).ToArray();
        CheckConflicts(rows, items, policy);
        await ObserveTempoTargetsAsync(items, rows, policy, token);
        return new AudioGainPlan(folder, policy, new(), null, items, rows, options, videoTempo: true)
        {
            UseInputFolders = outputFolder == null, DeleteOriginals = deleteOriginals
        };
    }, token);

    private static AudioGainRow VideoTempoRow(AudioGainItem item, decimal tempoPercent, string destination, string suffix)
    {
        string? issue = item.Error ?? (item.VideoDuration == null ? "Read the video before planning a tempo change." : null);
        var status = issue != null ? AudioGainStatus.Blocked : tempoPercent == 100 ? AudioGainStatus.Skipped : AudioGainStatus.Ready;
        return new AudioGainRow(item.Source, issue == null ? Path.Combine(destination, AudioAdjustmentNames.FileName(item.Source, suffix)) : null,
            null, null, null, null, null, null, status, issue ??
                (tempoPercent == 100 ? "Choose a tempo above or below 100%." : "Ready. Video and audio will be re-encoded."))
        {
            SourceDuration = item.VideoDuration,
            VideoTiming = item.VideoDuration is { Ticks: > 0 } duration && duration.Ticks <= TimeSpan.MaxValue.Ticks / 2
                ? new(tempoPercent, ScaleVideoDuration(duration, tempoPercent)) : null
        };
    }

    internal static TimeSpan ScaleVideoDuration(TimeSpan duration, decimal tempoPercent) =>
        TimeSpan.FromTicks((long)decimal.Round(duration.Ticks * 100m / tempoPercent));

    private static async Task StageVideoTempoAsync(string workspace, string staged, AudioGainRow row, CancellationToken token, Action<int> progress)
    {
        var info = await VideoTempoMedia.ProbeAsync(staged, token);
        if (VideoTempoMedia.Issue(info, staged) is { } issue) throw new InvalidDataException(issue);
        if (row.VideoTiming is not { } timing || info.Duration != row.SourceDuration)
            throw new InvalidDataException("Video duration differs from the approved preview.");
        string encoded = Path.Combine(workspace, Guid.NewGuid().ToString("N") + Path.GetExtension(staged));
        await VideoTempoMedia.EncodeAsync(staged, encoded, info, timing.OutputDuration, timing.TempoPercent, token, progress);
        File.Move(encoded, staged, overwrite: true);
    }
}
