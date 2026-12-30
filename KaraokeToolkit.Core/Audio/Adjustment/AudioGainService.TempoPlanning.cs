using System.Diagnostics;
using System.Runtime.InteropServices;
using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Video;

namespace KaraokeToolkit.Core.Audio.Adjustment;

public sealed partial class AudioGainService
{
    public async Task<AudioGainScan> ScanTempoAsync(IReadOnlyList<string> inputs, bool recurse,
        IProgress<ConversionProgress>? progress = null, CancellationToken token = default, IProgress<AudioScanUpdate>? preview = null)
    {
        var (selection, sources) = CollectInputs(inputs, recurse, path => IsZip(path) || IsTempoMember(path) || VideoTempoMedia.IsSupportedPath(path), token);
        var items = FindTempoTracks(sources, token).OrderBy(item => item.Source, InputSelection.Paths).ToArray();
        var clock = Stopwatch.StartNew();
        Report(progress, clock, items.Length, 0, "Reading tracks…");
        for (int i = 0; i < items.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var item = items[i];
            preview?.Report(new(i, item.Source));
            if (item.Error == null)
            {
                try
                {
                    items[i] = VideoTempoMedia.IsSupportedPath(item.Source)
                        ? await ScanVideoAsync(item.Source, token)
                        : await ScanTempoTrackAsync(item, token);
                }
                catch (Exception error) when (IsItemError(error)) { items[i] = item with { Error = error.Message }; }
            }
            var result = items[i];
            preview?.Report(new(i, item.Source, true,
                result.VideoDuration ?? (result.Measurement is { } m ? TimeSpan.FromMicroseconds(m.DurationUs) : null),
                Error: result.Error, Format: result.AudioFormat));
            Report(progress, clock, items.Length, i + 1, $"Read {i + 1} of {items.Length} tracks.");
        }
        return new(selection, items) { SelectedFiles = sources };
    }

    private static bool IsTempoMember(string path) => IsLooseAudio(path) ||
        KaraokeArchive.AudioExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) || IsGraphics(path);

    private static bool IsGraphics(string path) => Path.GetExtension(path).Equals(".cdg", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<AudioGainItem> FindTempoTracks(IEnumerable<string> sources, CancellationToken token)
    {
        foreach (var folder in sources.GroupBy(path => Path.GetDirectoryName(path)!, InputSelection.Paths))
        {
            token.ThrowIfCancellationRequested();
            var members = folder.Where(path => IsTempoMember(path) && File.Exists(path)).ToArray();
            foreach (string path in folder.Except(members, InputSelection.Paths))
                yield return new(path, Error: IsZip(path) || VideoTempoMedia.IsSupportedPath(path) ? null :
                    "Select an existing supported audio file and its matching CDG, a single-track karaoke ZIP, or an MP4 or AVI video.");
            if (members.Length == 0) continue;
            RunSession.CheckPlainPath(folder.Key);
            var siblings = Directory.EnumerateFiles(folder.Key).Where(IsTempoMember)
                .ToLookup(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase);
            foreach (var selected in members.GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase))
            {
                token.ThrowIfCancellationRequested();
                var audio = siblings[selected.Key].Where(path => !IsGraphics(path)).ToArray();
                var graphics = siblings[selected.Key].Where(IsGraphics).ToArray();
                if (audio.Length == 1 && graphics.Length == 1 && IsLooseAudio(audio[0]))
                    yield return new(audio[0], Graphics: graphics[0]);
                else
                {
                    string reason = audio.Length == 1 && !IsLooseAudio(audio[0]) ? "Unsupported audio format." :
                        "A loose track requires exactly one audio file and one CDG with the same filename stem.";
                    yield return new(selected.First(), Error: reason);
                }
            }
        }
    }

    private static async Task<AudioGainItem> ScanTempoTrackAsync(AudioGainItem item, CancellationToken token)
    {
        string hash = await HashAsync(item.Source, token);
        string? graphicsHash = item.Graphics == null ? null : await HashAsync(item.Graphics, token);
        var scratch = IsZip(item.Source) ? Directory.CreateTempSubdirectory("KaraokeToolkitTempo-") : null;
        try
        {
            string audio = item.Source, graphics = item.Graphics!;
            if (scratch != null)
            {
                var pair = await AudioGainArchive.ExtractPairAsync(audio, scratch.FullName, token);
                (audio, graphics) = (pair.Audio.Path, pair.Graphics.Path);
            }
            var commands = CdgTempoScheduler.Read(await File.ReadAllBytesAsync(graphics, token), token);
            var (stream, _) = await AudioGainMedia.GetEncodingAsync(audio, token, verifyContainer: true);
            var measurement = await AudioGainMedia.MeasureLengthAsync(audio, stream.SampleRateHz, token);
            if (await HashAsync(item.Source, token) != hash ||
                item.Graphics != null && await HashAsync(item.Graphics, token) != graphicsHash)
                throw new IOException("Audio or graphics changed during the scan.");
            string format = $"{Path.GetExtension(audio)[1..].ToUpperInvariant()} ({stream.CodecName})";
            return item with { SourceHash = hash, GraphicsHash = graphicsHash, Measurement = measurement,
                Commands = commands, AudioFormat = format };
        }
        finally { scratch?.Delete(recursive: true); }
    }

    public Task<AudioGainPlan> PlanTempoAsync(AudioGainScan scan, AudioTempoOptions options, string? outputFolder,
        OverwritePolicy policy, CancellationToken token = default, bool deleteOriginals = false) => Task.Run(async () =>
    {
        options.Validate();
        string folder = CheckOutputFolder(scan, outputFolder, policy, true, deleteOriginals);
        string suffix = AudioAdjustmentNames.Suffix(null, options);
        var rows = new AudioGainRow[scan.Items.Length];
        var items = scan.Items.ToArray();
        for (int i = 0; i < rows.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var item = items[i];
            string destination = OutputFolder(item, outputFolder, folder);
            if (VideoTempoMedia.IsSupportedPath(item.Source))
            {
                rows[i] = VideoTempoRow(item, options.TempoPercent, destination, suffix);
                continue;
            }
            var row = new AudioGainRow(item.Source, null, null, null, null, null, null, null,
                AudioGainStatus.Blocked, item.Error ?? "Read the audio and graphics before planning a tempo change.");
            if (item.Measurement != null && item.Commands != null)
            {
                var schedule = Schedule(item.Commands, options, token);
                if (schedule.CanApply && options.TempoPercent != 100) items[i] = item with { SlotHash = SlotHash(schedule) };
                var timing = Timing(schedule, options, item.Measurement, item.AudioFormat!);
                row = row with
                {
                    Output = Path.Combine(destination, AudioAdjustmentNames.FileName(item.Source, suffix)),
                    GraphicsOutput = item.Graphics == null ? null :
                        Path.Combine(destination, AudioAdjustmentNames.FileName(item.Graphics, suffix, item.Source)),
                    SourceDuration = TimeSpan.FromMicroseconds(item.Measurement.DurationUs), Timing = timing,
                    Status = options.TempoPercent == 100 ? AudioGainStatus.Skipped : !schedule.CanApply ? AudioGainStatus.Blocked :
                        schedule.UsedCatchUp ? AudioGainStatus.Limited : AudioGainStatus.Ready,
                    Message = options.TempoPercent == 100 ? "Choose a tempo above or below 100%." :
                        schedule.Problem ?? (schedule.UsedCatchUp ? "Uses catch-up within the selected maximum delay." : "Ready.")
                };
                if (!schedule.CanApply && options.TempoPercent != 100 && options.VideoFallback is { } video)
                    row = row with
                    {
                        ExportVideo = true, Status = AudioGainStatus.Ready, GraphicsOutput = null,
                        Output = Path.ChangeExtension(row.Output, VideoOptions.Extension(video.VideoContainer)),
                        Message = $"Export as {video.VideoContainer} video. {schedule.Problem}"
                    };
            }
            rows[i] = row;
        }
        CheckConflicts(rows, items, policy, scan.SelectedFiles);
        await ObserveTempoTargetsAsync(items, rows, policy, token);
        return new AudioGainPlan(folder, policy, new(), null, items, rows, options)
        {
            UseInputFolders = outputFolder == null, DeleteOriginals = deleteOriginals
        };
    }, token);

    private static async Task ObserveTempoTargetsAsync(AudioGainItem[] items, AudioGainRow[] rows, OverwritePolicy policy,
        CancellationToken token)
    {
        if (policy != OverwritePolicy.Replace) return;
        for (int i = 0; i < rows.Length; i++)
        {
            if (!CanApply(rows[i])) continue;
            try
            {
                var hashes = new List<string?>();
                foreach (string target in Outputs(rows[i]))
                    hashes.Add(RunSession.CheckPlainPath(target) == null ? null : await HashAsync(target, token));
                items[i] = items[i] with { ApprovedTargets = hashes.ToArray() };
            }
            catch (Exception error) when (IsItemError(error))
            { rows[i] = rows[i] with { Status = AudioGainStatus.Blocked, Message = error.Message }; }
        }
    }

    private static CdgTempoSchedule Schedule(CdgTempoCommands commands, AudioTempoOptions options, CancellationToken token) =>
        CdgTempoScheduler.Plan(commands, options.TempoPercent, options.ToleranceMilliseconds, options.AllowCatchUp,
            options.MaximumDelayMilliseconds, token);

    // Recovery also checks the exact slot sequence, in case a newer scheduler would choose
    // different command times with the same aggregate timing statistics.
    private static string SlotHash(CdgTempoSchedule schedule) =>
        RecoveryFingerprint.HashBytes(MemoryMarshal.AsBytes(schedule.Slots.AsSpan()));

    private static AudioTempoTiming Timing(CdgTempoSchedule schedule, AudioTempoOptions options,
        AudioGainMeasurement measurement, string format) =>
        new(options.TempoPercent, format, TimeSpan.FromMicroseconds(measurement.DurationUs * 100.0 / (double)options.TempoPercent),
            schedule.InputPacketCount, schedule.OutputPacketCount, schedule.CommandCount, schedule.WorstEarlyMilliseconds,
            schedule.WorstLateMilliseconds, schedule.WorstEarlyAtMilliseconds, schedule.WorstLateAtMilliseconds,
            schedule.MinimumWorstShiftMilliseconds, schedule.MaximumSupportedTempoPercent, schedule.UsedCatchUp);
}
