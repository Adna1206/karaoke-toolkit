using System.Text.Json.Serialization;
using System.Diagnostics;
using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Video;

namespace KaraokeToolkit.Core.Audio.Adjustment;

internal sealed record AudioGainItem(string Source, string? SourceHash = null, string? Graphics = null,
    string? GraphicsHash = null, AudioGainMeasurement? Measurement = null, string? Error = null)
{
    [JsonIgnore] internal CdgTempoCommands? Commands { get; init; }
    [JsonIgnore] internal string? AudioFormat { get; init; }
    [JsonIgnore] internal TimeSpan? VideoDuration { get; init; }
    // A null member means the output was absent at preview or conflict review.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string?[]? ApprovedTargets { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SlotHash { get; init; }
}

public sealed class AudioGainScan
{
    internal AudioGainScan(string[] inputs, AudioGainItem[] items) => (Inputs, Items) = (inputs, items);
    internal string[] Inputs { get; }
    internal AudioGainItem[] Items { get; }
    public bool HasAudioGraphics => Items.Any(item => !VideoTempoMedia.IsSupportedPath(item.Source));
    internal IReadOnlySet<string>? SelectedFiles { get; init; }
}

public sealed record AudioScanUpdate(int Index, string Source, bool Completed = false,
    TimeSpan? Duration = null, double? Lufs = null, double? PeakDbtp = null, string? Error = null, string? Format = null);

public sealed partial class AudioGainService
{
    public Task<AudioGainScan> ScanAsync(IReadOnlyList<string> inputs, bool recurse,
        IProgress<ConversionProgress>? progress = null, CancellationToken token = default,
        IProgress<AudioScanUpdate>? preview = null) =>
        ScanGainOrKeyAsync(inputs, recurse, false, progress, token, preview);

    public Task<AudioGainScan> ScanKeyAsync(IReadOnlyList<string> inputs, bool recurse,
        IProgress<ConversionProgress>? progress = null, CancellationToken token = default,
        IProgress<AudioScanUpdate>? preview = null) =>
        ScanGainOrKeyAsync(inputs, recurse, true, progress, token, preview);

    private static async Task<AudioGainScan> ScanGainOrKeyAsync(IReadOnlyList<string> inputs, bool recurse, bool key,
        IProgress<ConversionProgress>? progress, CancellationToken token, IProgress<AudioScanUpdate>? preview)
    {
        var (selection, sources) = CollectInputs(inputs, recurse,
            path => IsSupportedInput(path) || key && VideoTempoMedia.IsSupportedPath(path), token);
        var results = new List<AudioGainItem>();
        var companions = new Dictionary<string, ILookup<string, string>>(InputSelection.Paths);
        var clock = Stopwatch.StartNew();
        Report(progress, clock, sources.Count, 0, "Measuring audio…");
        foreach (string source in sources.Order(InputSelection.Paths))
        {
            token.ThrowIfCancellationRequested();
            preview?.Report(new(results.Count, source));
            try
            {
                var item = key && VideoTempoMedia.IsSupportedPath(source)
                    ? await MeasureVideoKeyAsync(source, token) : await MeasureAudioAsync(source, key, companions, token);
                if (item.SourceHash != await HashAsync(source, token)) throw new IOException("Source changed while measuring.");
                results.Add(item);
            }
            catch (Exception error) when (IsItemError(error))
            {
                results.Add(new(source, Error: error.Message));
            }
            var result = results[^1];
            preview?.Report(new(results.Count - 1, source, true,
                result.VideoDuration ?? (key && result.Measurement is { } m ? TimeSpan.FromMicroseconds(m.DurationUs) : null),
                result.Measurement?.Lufs, result.Measurement?.PeakDbtp, result.Error));
            Report(progress, clock, sources.Count, results.Count, $"Measured {results.Count} of {sources.Count} files.");
        }
        return new(selection, results.ToArray());
    }

    private static async Task<AudioGainItem> MeasureAudioAsync(string source, bool key,
        Dictionary<string, ILookup<string, string>> companions, CancellationToken token)
    {
        if (!IsSupportedInput(source)) throw new NotSupportedException("Unsupported audio file extension.");
        string hash = await HashAsync(source, token);
        string? graphics = IsZip(source) ? null : FindGraphics(source, companions, token);
        string? graphicsHash = graphics == null ? null : await HashAsync(graphics, token);
        return new(source, hash, graphics, graphicsHash, await MeasureSourceAsync(source, key, token));
    }

    private static async Task<AudioGainItem> MeasureVideoKeyAsync(string source, CancellationToken token)
    {
        string hash = await HashAsync(source, token);
        var info = await VideoKeyMedia.ReadAsync(source, token);
        var measurement = await AudioGainMedia.MeasureLengthAsync(source, info.PrimaryAudioStream!.SampleRateHz, token);
        return new(source, hash, Measurement: measurement) { VideoDuration = info.Duration };
    }

    private static (string[] Selection, HashSet<string> Sources) CollectInputs(IReadOnlyList<string> inputs,
        bool recurse, Func<string, bool> include, CancellationToken token)
    {
        if (inputs.Count == 0) throw new ArgumentException("Select at least one file or folder.");
        string[] selection = inputs.Select(p => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(p))).Distinct(InputSelection.Paths).ToArray();
        var sources = new HashSet<string>(InputSelection.Paths);
        foreach (string path in selection)
        {
            token.ThrowIfCancellationRequested();
            CheckScope(path);
            if (Directory.Exists(path))
            {
                RunSession.CheckPlainPath(path);
                foreach (string folder in ConversionService.EnumerateFolders(path, recurse, token))
                {
                    token.ThrowIfCancellationRequested();
                    sources.UnionWith(InputSelection.ScanEntries(Directory.EnumerateFiles(folder), token).Where(include));
                }
            }
            else sources.Add(path);
        }
        return (selection, sources);
    }

    private static string? FindGraphics(string source, Dictionary<string, ILookup<string, string>> cache, CancellationToken token)
    {
        string folder = Path.GetDirectoryName(source)!;
        if (!cache.TryGetValue(folder, out var graphics))
            cache[folder] = graphics = InputSelection.ScanEntries(Directory.EnumerateFiles(folder), token)
                .Where(path => Path.GetExtension(path).Equals(".cdg", StringComparison.OrdinalIgnoreCase))
                .ToLookup(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase);
        var companions = graphics[Path.GetFileNameWithoutExtension(source)].ToArray();
        if (companions.Length > 1) throw new InvalidDataException("Multiple matching CDG files.");
        return companions.SingleOrDefault();
    }

    private static async Task<AudioGainMeasurement> MeasureSourceAsync(string source, bool key, CancellationToken token)
    {
        var scratch = IsZip(source) ? Directory.CreateTempSubdirectory("KaraokeToolkitAudioGain-") : null;
        try
        {
            string audio = scratch == null ? source : (await AudioGainArchive.ExtractAudioAsync(source, scratch.FullName, token)).Path;
            var (stream, _) = await AudioGainMedia.GetEncodingAsync(audio, token);
            return key ? await AudioGainMedia.MeasureLengthAsync(audio, stream.SampleRateHz, token)
                : await AudioGainMedia.MeasureAsync(audio, token);
        }
        finally { scratch?.Delete(recursive: true); }
    }

    public AudioGainPlan Plan(AudioGainScan scan, AudioGainOptions options, string? outputFolder, OverwritePolicy policy)
    {
        options.Validate();
        return BuildPlan(scan, options, null, outputFolder, policy);
    }

    public AudioGainPlan PlanKey(AudioGainScan scan, AudioKeyOptions options, string? outputFolder, OverwritePolicy policy,
        bool deleteOriginals = false)
    {
        options.Validate();
        return BuildPlan(scan, new(), options, outputFolder, policy, deleteOriginals);
    }

    private static AudioGainPlan BuildPlan(AudioGainScan scan, AudioGainOptions options, AudioKeyOptions? key,
        string? outputFolder, OverwritePolicy policy, bool deleteOriginals = false)
    {
        string folder = CheckOutputFolder(scan, outputFolder, policy, key != null || outputFolder == null, deleteOriginals);
        var rows = scan.Items.Select(item => BuildRow(item, options, key, outputFolder == null,
            OutputFolder(item, outputFolder, folder))).ToArray();
        CheckConflicts(rows, scan.Items, policy);
        return new(folder, policy, options, key, scan.Items, rows)
        {
            UseInputFolders = outputFolder == null, DeleteOriginals = deleteOriginals
        };
    }

    private static string OutputFolder(AudioGainItem item, string? requested, string folder) =>
        requested == null ? Path.GetDirectoryName(item.Source)! : folder;

    private static string CheckOutputFolder(AudioGainScan scan, string? outputFolder, OverwritePolicy policy,
        bool adjusted, bool deleteOriginals)
    {
        if (!Enum.IsDefined(policy))
            throw new ArgumentException("Choose a valid policy for existing output copies.");
        if (deleteOriginals && !adjusted)
            throw new ArgumentException("Delete originals is available for key and tempo changes.");
        if (adjusted && outputFolder == null)
            outputFolder = Directory.Exists(scan.Inputs[0]) ? scan.Inputs[0] : Path.GetDirectoryName(scan.Inputs[0]);
        if (string.IsNullOrWhiteSpace(outputFolder) || !Path.IsPathFullyQualified(outputFolder) || !Directory.Exists(outputFolder))
            throw new ArgumentException("Choose an existing absolute output folder.");
        string folder = Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(outputFolder));
        CheckScope(folder);
        RunSession.CheckPlainPath(folder);
        if (!adjusted && (scan.Inputs.Any(p => Directory.Exists(p) && RunSession.Within(p, folder)) ||
            scan.Items.Any(item => InputSelection.Paths.Equals(Path.GetDirectoryName(item.Source), folder))))
            throw new ArgumentException("Choose an output folder outside the selected source folders.");

        return folder;
    }

    private static void CheckConflicts(AudioGainRow[] rows, AudioGainItem[] items, OverwritePolicy policy,
        IReadOnlySet<string>? selectedFiles = null)
    {
        var sources = items.SelectMany(item => item.Graphics == null ? new[] { item.Source } : [item.Source, item.Graphics])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // A blocked group may have more selected files than its single preview row can represent.
        if (selectedFiles != null) sources.UnionWith(selectedFiles);
        var duplicates = rows.Where(CanApply).SelectMany(Outputs).GroupBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (!CanApply(row)) continue;
            if (Outputs(row).Any(sources.Contains))
                rows[i] = row with { Status = AudioGainStatus.Blocked, Message = "An output path matches a selected original." };
            else if (Outputs(row).Any(duplicates.Contains))
                rows[i] = row with { Status = AudioGainStatus.Blocked, Message = "Multiple inputs target the same output." };
            else if (Outputs(row).Any(Directory.Exists))
                rows[i] = row with { Status = AudioGainStatus.Blocked, Message = "An output path is an existing folder." };
            else if (policy is OverwritePolicy.Fail or OverwritePolicy.Skip && Outputs(row).Any(File.Exists))
                rows[i] = row with { Status = policy == OverwritePolicy.Skip ? AudioGainStatus.Skipped : AudioGainStatus.Blocked,
                    Message = "An output file already exists." };
            else if (policy == OverwritePolicy.Ask && Outputs(row).Any(File.Exists))
                rows[i] = row with { Message = row.Message + " Review existing outputs at the end." };
            else if (policy == OverwritePolicy.Replace && Outputs(row).Any(File.Exists))
                rows[i] = row with { Message = row.Message + " Existing output will be replaced." };
        }
    }

    internal static bool CanApply(AudioGainRow row) => row.Status is AudioGainStatus.Ready or AudioGainStatus.Limited;
    internal static string[] Outputs(AudioGainRow row) => row.Output == null ? [] :
        row.GraphicsOutput == null ? [row.Output] : [row.Output, row.GraphicsOutput];

    internal static (double? Gain, bool ExceedsCeiling) PlannedGain(AudioGainOptions options, AudioGainMeasurement? measured)
    {
        if (measured?.PeakDbtp is not double peak || options.Mode == AudioGainMode.Loudness && measured.Lufs == null)
            return default;
        double allowed = options.PeakCeilingDbtp - peak;
        double requested = options.Mode switch
        {
            AudioGainMode.Loudness => options.TargetLufs - measured.Lufs!.Value,
            AudioGainMode.Peak => allowed,
            _ => options.OffsetDb
        };
        bool exceeds = requested > allowed + 0.00001;
        return (exceeds && options.Mode == AudioGainMode.Loudness ? allowed : requested, exceeds);
    }

    private static AudioGainRow BuildRow(AudioGainItem item, AudioGainOptions options, AudioKeyOptions? key, bool useInputFolders, string folder)
    {
        if (item.Measurement is not { } measured || key == null && item.VideoDuration != null)
            return new(item.Source, null, null, null, null, null, null, null, AudioGainStatus.Blocked,
                item.Error ?? "Choose Change Audio Key to adjust video audio.");
        var adjustment = key == null ? PlannedGain(options, measured) : default;
        string suffix = useInputFolders && adjustment.Gain is double planned
            ? AudioAdjustmentNames.GainSuffix(planned) : AudioAdjustmentNames.Suffix(key, null);
        string audio = Path.Combine(folder, AudioAdjustmentNames.FileName(item.Source, suffix));
        string? graphics = item.Graphics == null ? null :
            Path.Combine(folder, AudioAdjustmentNames.FileName(item.Graphics, suffix, item.Source));
        var row = new AudioGainRow(item.Source, audio, graphics, measured.Lufs, measured.PeakDbtp,
            null, null, null, AudioGainStatus.Skipped, "Audio has no measurable level for this mode.");
        if (key != null)
        {
            row = row with { Semitones = key.Semitones, SourceDuration = item.VideoDuration ?? TimeSpan.FromMicroseconds(measured.DurationUs),
                CurrentLufs = null, CurrentPeakDbtp = null };
            if (key.Semitones == 0 || !(measured.HasSignal ?? measured.PeakDbtp != null))
                return row with { Message = key.Semitones == 0 ? "Choose a non-zero key change." : "Audio has no measurable signal." };
            if (measured.Samples <= 0)
                return row with { Status = AudioGainStatus.Blocked, Message = "Could not measure the decoded audio length." };
            return row with { Status = AudioGainStatus.Ready, Message = "Ready." };
        }
        if (adjustment.Gain is not double gain) return row;
        if (options.Mode == AudioGainMode.Offset && adjustment.ExceedsCeiling)
            return row with { Message = "Requested adjustment exceeds the true-peak ceiling." };
        bool limited = adjustment.ExceedsCeiling;
        return row with
        {
            GainDb = gain, EstimatedLufs = measured.Lufs + gain, EstimatedPeakDbtp = measured.PeakDbtp + gain,
            Status = limited ? AudioGainStatus.Limited : AudioGainStatus.Ready,
            Message = limited ? "Limited by true-peak ceiling." : "Ready."
        };
    }
}
