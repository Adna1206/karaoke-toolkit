using System.Diagnostics;
using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.Audio.Adjustment;

internal sealed record AudioGainItem(string Source, string? SourceHash = null, string? Graphics = null,
    string? GraphicsHash = null, AudioGainMeasurement? Measurement = null, string? Error = null);

public sealed class AudioGainScan
{
    internal AudioGainScan(string[] inputs, AudioGainItem[] items) => (Inputs, Items) = (inputs, items);
    internal string[] Inputs { get; }
    internal AudioGainItem[] Items { get; }
}

public sealed partial class AudioGainService
{
    public async Task<AudioGainScan> ScanAsync(IReadOnlyList<string> inputs, bool recurse,
        IProgress<ConversionProgress>? progress = null, CancellationToken token = default)
    {
        if (inputs.Count == 0) throw new ArgumentException("Select at least one audio file, karaoke ZIP or folder.");
        string[] selection = inputs.Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p))).Distinct(InputSelection.Paths).ToArray();
        var sources = new HashSet<string>(InputSelection.Paths);
        foreach (string path in selection)
        {
            token.ThrowIfCancellationRequested();
            CheckScope(path);
            if (Directory.Exists(path))
            {
                RunSession.CheckPlainPath(path);
                foreach (string folder in ConversionService.EnumerateFolders(path, recurse))
                {
                    token.ThrowIfCancellationRequested();
                    sources.UnionWith(Directory.EnumerateFiles(folder).Where(IsSupportedInput));
                }
            }
            else sources.Add(path);
        }
        var results = new List<AudioGainItem>();
        var clock = Stopwatch.StartNew();
        Report(progress, clock, sources.Count, 0, "Measuring audio…");
        foreach (string source in sources.Order(InputSelection.Paths))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (!IsSupportedInput(source)) throw new NotSupportedException("Unsupported audio file extension.");
                string hash = await HashAsync(source, token);
                string? graphics = IsZip(source) ? null : FindGraphics(source);
                string? graphicsHash = graphics == null ? null : await HashAsync(graphics, token);
                var measurement = await MeasureSourceAsync(source, token);
                if (hash != await HashAsync(source, token)) throw new IOException("Audio changed while measuring.");
                results.Add(new(source, hash, graphics, graphicsHash, measurement));
            }
            catch (Exception error) when (IsItemError(error))
            {
                results.Add(new(source, Error: error.Message));
            }
            Report(progress, clock, sources.Count, results.Count, $"Measured {results.Count} of {sources.Count} files.");
        }
        return new(selection, results.ToArray());
    }

    private static string? FindGraphics(string source)
    {
        string[] companions = Directory.GetFiles(Path.GetDirectoryName(source)!).Where(path =>
            Path.GetExtension(path).Equals(".cdg", StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileNameWithoutExtension(path).Equals(Path.GetFileNameWithoutExtension(source), StringComparison.OrdinalIgnoreCase)).ToArray();
        if (companions.Length > 1) throw new InvalidDataException("Multiple matching CDG files.");
        return companions.SingleOrDefault();
    }

    private static async Task<AudioGainMeasurement> MeasureSourceAsync(string source, CancellationToken token)
    {
        var scratch = IsZip(source) ? Directory.CreateTempSubdirectory("KaraokeToolkitAudioGain-") : null;
        try
        {
            string audio = scratch == null ? source : (await AudioGainArchive.ExtractAudioAsync(source, scratch.FullName, token)).Path;
            await AudioGainMedia.GetEncodingAsync(audio, token);
            return await AudioGainMedia.MeasureAsync(audio, token);
        }
        finally { scratch?.Delete(recursive: true); }
    }

    public AudioGainPlan Plan(AudioGainScan scan, AudioGainOptions options, string outputFolder, OverwritePolicy policy)
    {
        options.Validate();
        return BuildPlan(scan, options, null, outputFolder, policy);
    }

    public AudioGainPlan PlanKey(AudioGainScan scan, AudioKeyOptions options, string outputFolder, OverwritePolicy policy)
    {
        options.Validate();
        return BuildPlan(scan, new(), options, outputFolder, policy);
    }

    private static AudioGainPlan BuildPlan(AudioGainScan scan, AudioGainOptions options, AudioKeyOptions? key,
        string outputFolder, OverwritePolicy policy)
    {
        if (policy is not (OverwritePolicy.Fail or OverwritePolicy.Skip or OverwritePolicy.Replace))
            throw new ArgumentException("Choose Fail, Skip or Replace for existing output copies.");
        if (string.IsNullOrWhiteSpace(outputFolder) || !Path.IsPathFullyQualified(outputFolder) || !Directory.Exists(outputFolder))
            throw new ArgumentException("Choose an existing absolute output folder.");
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputFolder));
        CheckScope(folder);
        RunSession.CheckPlainPath(folder);
        if (scan.Inputs.Any(p => Directory.Exists(p) && RunSession.Within(p, folder)) ||
            scan.Items.Any(item => InputSelection.Paths.Equals(Path.GetDirectoryName(item.Source), folder)))
            throw new ArgumentException("Choose an output folder outside the selected source folders.");

        var rows = scan.Items.Select(item => BuildRow(item, options, key, folder)).ToArray();
        var duplicates = rows.Where(CanApply).SelectMany(Outputs).GroupBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (!CanApply(row)) continue;
            if (Outputs(row).Any(duplicates.Contains))
                rows[i] = row with { Status = AudioGainStatus.Blocked, Message = "Multiple inputs target the same output." };
            else if (Outputs(row).Any(Directory.Exists))
                rows[i] = row with { Status = AudioGainStatus.Blocked, Message = "An output path is an existing folder." };
            else if (policy != OverwritePolicy.Replace && Outputs(row).Any(File.Exists))
                rows[i] = row with { Status = policy == OverwritePolicy.Skip ? AudioGainStatus.Skipped : AudioGainStatus.Blocked,
                    Message = "An output file already exists." };
            else if (policy == OverwritePolicy.Replace && Outputs(row).Any(File.Exists))
                rows[i] = row with { Message = row.Message + " Existing output will be replaced." };
        }
        return new(folder, policy, options, key, scan.Items, rows);
    }

    internal static bool CanApply(AudioGainRow row) => row.Status is AudioGainStatus.Ready or AudioGainStatus.Limited;
    internal static string[] Outputs(AudioGainRow row) => row.Output == null ? [] :
        row.GraphicsOutput == null ? [row.Output] : [row.Output, row.GraphicsOutput];

    private static AudioGainRow BuildRow(AudioGainItem item, AudioGainOptions options, AudioKeyOptions? key, string folder)
    {
        if (item.Measurement is not { } measured)
            return new(item.Source, null, null, null, null, null, null, null, AudioGainStatus.Blocked, item.Error!);
        string audio = Path.Combine(folder, Path.GetFileName(item.Source));
        string? graphics = item.Graphics == null ? null : Path.Combine(folder, Path.GetFileName(item.Graphics));
        var row = new AudioGainRow(item.Source, audio, graphics, measured.Lufs, measured.PeakDbtp,
            null, null, null, AudioGainStatus.Skipped, "Audio has no measurable level for this mode.");
        if (key != null)
        {
            row = row with { Semitones = key.Semitones, SourceDuration = TimeSpan.FromMicroseconds(measured.DurationUs),
                CurrentLufs = null, CurrentPeakDbtp = null };
            if (key.Semitones == 0 || measured.PeakDbtp == null)
                return row with { Message = key.Semitones == 0 ? "Choose a non-zero key change." : "Audio has no measurable signal." };
            if (measured.Samples <= 0)
                return row with { Status = AudioGainStatus.Blocked, Message = "Could not measure the decoded audio length." };
            return row with { Status = AudioGainStatus.Ready, Message = "Ready." };
        }
        if (measured.PeakDbtp is not double peak || options.Mode == AudioGainMode.Loudness && measured.Lufs == null) return row;
        double requested = options.Mode switch
        {
            AudioGainMode.Loudness => options.TargetLufs - measured.Lufs!.Value,
            AudioGainMode.Peak => options.PeakCeilingDbtp - peak,
            _ => options.OffsetDb
        };
        double allowed = options.PeakCeilingDbtp - peak;
        if (options.Mode == AudioGainMode.Offset && requested > allowed + 0.00001)
            return row with { Message = "Requested adjustment exceeds the true-peak ceiling." };
        bool limited = options.Mode == AudioGainMode.Loudness && requested > allowed + 0.00001;
        double gain = limited ? allowed : requested;
        return row with
        {
            GainDb = gain, EstimatedLufs = measured.Lufs + gain, EstimatedPeakDbtp = peak + gain,
            Status = limited ? AudioGainStatus.Limited : AudioGainStatus.Ready,
            Message = limited ? "Limited by true-peak ceiling." : "Ready."
        };
    }
}
