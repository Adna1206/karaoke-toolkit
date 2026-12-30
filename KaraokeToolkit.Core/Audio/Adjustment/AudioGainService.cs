using System.Diagnostics;
using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Video;

namespace KaraokeToolkit.Core.Audio.Adjustment;

public sealed partial class AudioGainService(RecoveryStore? recovery = null)
{
    private static readonly string[] LooseAudioExtensions = [".mp3", ".m4a", ".aac", ".wav", ".flac", ".wma", ".ogg"];
    public static IReadOnlyList<string> Extensions { get; } = Array.AsReadOnly<string>([.. LooseAudioExtensions, ".zip"]);
    public static IReadOnlyList<string> KeyExtensions { get; } = Array.AsReadOnly<string>([.. Extensions, .. VideoTempoMedia.Extensions]);
    public static IReadOnlyList<string> TempoExtensions { get; } = Array.AsReadOnly<string>([.. KeyExtensions, ".cdg"]);
    private readonly RecoveryStore recovery = recovery ?? new();
    private const RecoveryVerificationMode Verification = RecoveryVerificationMode.XxHash128;

    public Task<ConversionResult> ApplyAsync(AudioGainPlan plan, IProgress<ConversionProgress>? progress = null,
        CancellationToken token = default, ResolveOutputConflicts? resolveConflicts = null) => Task.Run(async () =>
    {
        token.ThrowIfCancellationRequested();
        string[] roots = plan.Items.Where((_, i) => CanApply(plan.Rows[i])).Select(i => Path.GetDirectoryName(i.Source)!)
            .Prepend(plan.Folder).Distinct(InputSelection.Paths).ToArray();
        if (!plan.Rows.Any(CanApply))
            return new ConversionResult(plan.Rows.Select(Rejected).ToArray(), false) { Found = plan.Rows.Count };
        WorkflowMoves.CheckApprovedRecovery(recovery, roots, token);
        using var session = new WorkflowSession(recovery, new WorkflowData
        {
            Kind = RecoveryKind.AudioGain, OperationId = plan.Operation,
            Roots = roots, VerificationMode = Verification, GainItems = plan.Items.ToArray(), GainRows = plan.Rows.ToArray(),
            GainOptions = plan.Options, KeyOptions = plan.Key, TempoOptions = plan.Tempo, GainPolicy = plan.Policy,
            NameAdjustedCopies = plan.UseInputFolders || plan.Key != null || plan.Tempo != null, LabelKeyInCopyNames = plan.Key != null,
            GainUseInputFolders = plan.UseInputFolders, GainDeleteOriginals = plan.DeleteOriginals
        });
        session.Enter();
        return await ApplySavedAsync(session, progress, token, resolveConflicts);
    }, token);

    public Task<ConversionResult> ResumeAsync(RecoveryJob job, IProgress<ConversionProgress>? progress = null,
        CancellationToken token = default, ResolveOutputConflicts? resolveConflicts = null) => Task.Run(async () =>
    {
        using var session = new WorkflowSession(recovery, job);
        if (session.Data.Kind != RecoveryKind.AudioGain) throw new IOException("This recovery job is not audio gain normalization.");
        session.Enter();
        if (session.Data.TempoOptions != null) session.VerifyExpected();
        session.RecoverTransaction();
        if (session.Data.GainPendingDeletion)
        {
            var row = session.Data.GainRows!.Single(row => InputSelection.Paths.Equals(row.Source, session.Data.GainCurrent));
            RetireOriginals(session, row);
            session.Data.GainCurrent = null;
            session.Data.Workspace = null;
            session.Save();
        }
        return await ApplySavedAsync(session, progress, token, resolveConflicts);
    }, token);

    private static async Task<ConversionResult> ApplySavedAsync(WorkflowSession session, IProgress<ConversionProgress>? progress,
        CancellationToken token, ResolveOutputConflicts? resolveConflicts)
    {
        var data = session.Data;
        var clock = Stopwatch.StartNew();
        int total = data.GainRows!.Length;
        string action = data.TempoOptions != null ? "Changing tempo…" :
            data.KeyOptions == null ? "Applying audio gain…" : "Changing audio key…";
        Report(progress, clock, total, data.GainResults.Count, action);
        var review = data.GainPolicy == OverwritePolicy.Ask && resolveConflicts != null
            ? new ConversionConflictReview(Path.GetDirectoryName(session.Journal)!) : null;
        await ProcessPassAsync(session, review, progress, clock, token);
        bool cancelled = token.IsCancellationRequested;
        if (!cancelled && review is { HasPendingWork: true })
        {
            Report(progress, clock, total, data.GainResults.Count, "Reviewing existing output files…");
            cancelled = !await ConversionConflictReview.ResolveAsync([review], resolveConflicts!, token);
            if (!cancelled)
            {
                review.IsApplying = true;
                await ProcessPassAsync(session, review, progress, clock, token);
            }
        }
        session.Finish();
        return new(data.GainRows.Where(r => data.GainResults.ContainsKey(r.Source)).Select(r => data.GainResults[r.Source]).ToArray(),
            cancelled || token.IsCancellationRequested) { Found = total, Elapsed = clock.Elapsed };
    }

    private static async Task ProcessPassAsync(WorkflowSession session, ConversionConflictReview? review,
        IProgress<ConversionProgress>? progress, Stopwatch clock, CancellationToken token)
    {
        var data = session.Data;
        int total = data.GainRows!.Length;
        for (int i = 0; i < total; i++)
        {
            var row = data.GainRows[i];
            if (data.GainResults.ContainsKey(row.Source)) continue;
            await OperationPause.WaitAsync(token);
            if (token.IsCancellationRequested) break;
            ConversionFileResult result;
            if (!CanApply(row)) result = Rejected(row);
            else
            {
                data.GainCurrent = row.Source;
                session.Save();
                Report(progress, clock, total, data.GainResults.Count, "Processing: " + row.Source, row.Source, "Processing");
                try
                {
                    int last = 0;
                    void Update(int percent)
                    {
                        if (percent <= last) return;
                        last = percent;
                        Report(progress, clock, total, data.GainResults.Count, "Processing: " + row.Source, percent: percent);
                    }
                    result = review is { IsApplying: true }
                        ? review.Publish(row.Source, token)
                        : await PublishAsync(session, i, review, token, Update);
                    if (data.GainPendingDeletion)
                    {
                        Report(progress, clock, total, data.GainResults.Count, "Removing originals: " + row.Source,
                            row.Source, "Removing originals", 98);
                        RetireOriginals(session, row);
                        result = data.GainResults[row.Source];
                    }
                }
                catch (ConversionConflictDeferredException)
                {
                    data.Workspace = null;
                    data.GainCurrent = null;
                    session.Save();
                    continue;
                }
                catch (Exception error) when (IsItemError(error) || error is OperationCanceledException && token.IsCancellationRequested)
                {
                    // Exception filters run before a synchronous review transaction has disposed its workspace.
                    if (session.HasPendingPublication || data.GainPendingDeletion) throw;
                    if (error is OperationCanceledException) break;
                    result = error is OutputSkippedException
                        ? new(row.Source, ConversionStatus.Skipped, [], "Existing output retained.")
                        : new(row.Source, ConversionStatus.Failed, [], error.Message);
                }
                data.Workspace = null;
                data.GainCurrent = null;
            }
            data.GainResults[row.Source] = result;
            session.Save();
            if (result.Status == ConversionStatus.Succeeded)
                Report(progress, clock, total, data.GainResults.Count, $"Processed {data.GainResults.Count} of {total} files.", percent: 100);
            else Report(progress, clock, total, data.GainResults.Count, result.Message, row.Source, result.Status.ToString(), 100);
        }
    }

    private static async Task<ConversionFileResult> PublishAsync(WorkflowSession session, int index, ConversionConflictReview? review, CancellationToken token, Action<int> update)
    {
        var data = session.Data;
        var item = data.GainItems![index];
        var row = data.GainRows![index];
        string folder = Path.GetDirectoryName(row.Output!)!;
        using var transaction = new FileTransaction(folder, Verification);
        string[] targets = Outputs(row);
        foreach (string output in targets)
            RunSession.CheckPlainPath(output);
        transaction.ObserveTargets(targets);
        if (data.TempoOptions != null || item.ApprovedTargets != null)
        {
            var observed = transaction.Observation.Targets;
            if (item.ApprovedTargets != null && !targets.Select(target => observed[target]).SequenceEqual(item.ApprovedTargets))
                throw new IOException("An output changed after the preview. Refresh the preview before replacing it.");
            if (targets.Any(target => observed[target] != null))
            {
                if (data.GainPolicy == OverwritePolicy.Skip) throw new OutputSkippedException();
                if (data.GainPolicy == OverwritePolicy.Fail) throw new IOException("An output file already exists.");
            }
        }
        update(5);
        void Encoding(int percent) => update(15 + percent * 65 / 100);
        RunSession.CheckPlainPath(item.Source);
        string staged = await transaction.CopyInputAsync(item.Source, token, item.SourceHash, row.ExportVideo ? null : Path.GetFileName(row.Output));
        string? graphics = null;
        if (item.Graphics != null)
        {
            RunSession.CheckPlainPath(item.Graphics);
            graphics = await transaction.CopyInputAsync(item.Graphics, token, item.GraphicsHash, Path.GetFileName(row.GraphicsOutput));
        }
        update(15);
        string suffix = data.NameAdjustedCopies ? AudioAdjustmentNames.Suffix(data.KeyOptions, data.TempoOptions, data.LabelKeyInCopyNames) : "";
        if (row.VideoTiming != null)
            await StageVideoTempoAsync(transaction.Workspace, staged, row, token, Encoding);
        else if (data.TempoOptions != null)
            await StageTempoAsync(transaction.Workspace, staged, graphics, item, row, data.TempoOptions, suffix, token, Encoding);
        else if (row.Semitones is int shift && VideoTempoMedia.IsSupportedPath(staged))
        {
            var info = await VideoKeyMedia.ReadAsync(staged, token);
            if (info.Duration != row.SourceDuration)
                throw new InvalidDataException("Video duration differs from the approved preview.");
            string encoded = Path.Combine(transaction.Workspace, Guid.NewGuid().ToString("N") + Path.GetExtension(staged));
            await VideoKeyMedia.EncodeAsync(staged, encoded, info, item.Measurement!, shift, token, Encoding);
            File.Move(encoded, staged, overwrite: true);
        }
        else if (row.Semitones != null || Math.Abs(row.GainDb!.Value) > 0.00001)
        {
            (ZipMemberReplacement Audio, ZipMemberReplacement Graphics)? pair = null;
            ZipMemberReplacement? member = null;
            if (IsZip(staged))
            {
                if (suffix.Length == 0)
                    member = await AudioGainArchive.ExtractAudioAsync(staged, transaction.Workspace, token);
                else
                {
                    pair = await AudioGainArchive.ExtractPairAsync(staged, transaction.Workspace, token);
                    member = pair.Value.Audio;
                }
            }
            string audio = member?.Path ?? staged;
            string encoded = Path.Combine(transaction.Workspace, Guid.NewGuid().ToString("N") + Path.GetExtension(audio));
            if (row.Semitones is int semitones)
            {
                await AudioGainMedia.EncodeAsync(audio, encoded, 0, token, semitones, item.Measurement!.Samples, progress: Encoding);
                var actual = await AudioGainMedia.MeasureAsync(encoded, token);
                CheckDuration(actual, item.Measurement);
                if (actual.PeakDbtp == null) throw new InvalidDataException("The key change produced no measurable audio.");
            }
            else
            {
                var verified = await EncodeWithPeakCheckAsync(audio, encoded, row, data.GainOptions!, item.Measurement!, token, Encoding);
                if (verified != row)
                {
                    row = verified;
                    data.GainRows[index] = row;
                    session.Save();
                }
            }
            if (member == null) File.Move(encoded, staged, overwrite: true);
            else
            {
                string rebuilt = Path.Combine(transaction.Workspace, Guid.NewGuid().ToString("N") + ".zip");
                var changed = AudioAdjustmentNames.Rename(member with { Path = encoded }, suffix);
                await ArchiveZipConverter.ConvertAsync(staged, rebuilt, new(), token, repackZip: true,
                    verification: Verification, replacements: pair is { } tracks
                        ? [changed, AudioAdjustmentNames.Rename(tracks.Graphics, suffix, member.Name)]
                        : [changed]);
                File.Move(rebuilt, staged, overwrite: true);
            }
        }
        update(90);
        if (row.ExportVideo)
        {
            staged = Path.Combine(transaction.Workspace, Path.GetFileName(row.Output!));
            graphics = null;
        }
        string[] originals = OriginalsToRemove(item, AudioGainRecovery.DeletesOriginals(data, row) && !AudioGainRecovery.UsesSeparateRetirement(data, row));
        foreach (string original in originals) RunSession.CheckPlainPath(original);
        string[] files = graphics == null ? [staged] : [staged, graphics];
        string message = GainMessage(row, originals.Length != 0);
        if (review != null)
        {
            var observed = transaction.Observation.Targets;
            if (observed.Values.Any(hash => hash != null))
            {
                data.GainItems[index] = item with { ApprovedTargets = targets.Select(path => observed[path]).ToArray() };
                review.DeferIfConflicting(row.Source, folder, transaction, files, originals, message, token);
            }
        }
        var policy = data.GainPolicy == OverwritePolicy.Ask ? OverwritePolicy.Fail : data.GainPolicy;
        update(96);
        var outputs = transaction.Commit(files, originals, policy, token);
        return new(row.Source, ConversionStatus.Succeeded, outputs, message);
    }

    private static void RetireOriginals(WorkflowSession session, AudioGainRow row)
    {
        var data = session.Data;
        var item = data.GainItems!.Single(item => InputSelection.Paths.Equals(item.Source, row.Source));
        using var destinationLease = AudioGainRecovery.VerifyPublishedOutputs(data, row);
        using var transaction = new FileTransaction(Path.GetDirectoryName(row.Source)!, Verification);
        transaction.ExpectOriginal(item.Source, item.SourceHash!);
        if (item.Graphics != null) transaction.ExpectOriginal(item.Graphics, item.GraphicsHash!);
        // Finish the active group once its adjusted files have been published.
        transaction.Commit([], OriginalsToRemove(item, true), OverwritePolicy.Fail, CancellationToken.None, retireOnly: true);
    }

    internal static string[] OriginalsToRemove(AudioGainItem item, bool deleteOriginals) => !deleteOriginals ? [] :
        item.Graphics == null ? [item.Source] : [item.Source, item.Graphics];

    private static async Task<AudioGainRow> EncodeWithPeakCheckAsync(string input, string output, AudioGainRow row,
        AudioGainOptions options, AudioGainMeasurement source, CancellationToken token, Action<int> progress)
    {
        double gain = row.GainDb!.Value, ceiling = options.PeakCeilingDbtp;
        for (int attempt = 0; ; attempt++)
        {
            await AudioGainMedia.EncodeAsync(input, output, gain, token, sourceSamples: source.Samples, progress: progress);
            var measured = await AudioGainMedia.MeasureAsync(output, token);
            CheckDuration(measured, source);
            // Allow for rounding in FFmpeg's reported true peak, while keeping full scale an absolute ceiling.
            if (measured.PeakDbtp is not double peak || peak <= Math.Min(ceiling + 0.05, 0))
                return gain == row.GainDb ? row : row with
                {
                    GainDb = gain, EstimatedLufs = measured.Lufs, EstimatedPeakDbtp = measured.PeakDbtp,
                    Status = AudioGainStatus.Limited, Message = "Reduced gain to keep the encoded output within the true-peak ceiling."
                };
            if (options.Mode == AudioGainMode.Offset || attempt == 2)
                throw new InvalidDataException("Encoded output exceeds the true-peak ceiling. Try a lower gain or target.");
            gain -= peak - ceiling + 0.1;
            File.Delete(output);
        }
    }

    private static void CheckDuration(AudioGainMeasurement actual, AudioGainMeasurement source)
    {
        if (Math.Abs(actual.DurationUs - source.DurationUs) > 80000)
            throw new InvalidDataException("Encoded audio duration differs from the source by more than 80 ms.");
    }

    internal static string GainMessage(AudioGainRow row, bool deletedOriginals) =>
        GainMessage(row) + (deletedOriginals ? " Originals deleted." : "");

    private static string GainMessage(AudioGainRow row)
    {
        if (row.ExportVideo)
            return FormattableString.Invariant($"Tempo {row.TempoPercent:0.#}%. Exported as video because the CDG exceeded timing limits.");
        if (row.VideoTiming is { } video)
            return FormattableString.Invariant($"Video tempo {video.TempoPercent:0.#}%. Pitch preserved.");
        if (row.Timing is { } timing)
        {
            string mode = timing.UsedCatchUp ? "Catch-up" : "Bounded timing";
            return FormattableString.Invariant($"Tempo {timing.TempoPercent:0.#}%. {mode}. Worst early {timing.WorstEarlyMilliseconds:0.###} ms, worst late {timing.WorstLateMilliseconds:0.###} ms.");
        }
        if (row.Semitones is int semitones) return FormattableString.Invariant($"Key shift {semitones:+0;-0;0} semitones.");
        return FormattableString.Invariant(
            $"Gain {row.GainDb:+0.00;-0.00;0.00} dB. {(row.Status == AudioGainStatus.Limited ? row.Message : "Audio verified and published.")}");
    }
    private static ConversionFileResult Rejected(AudioGainRow row) =>
        new(row.Source, row.Status == AudioGainStatus.Blocked ? ConversionStatus.Failed : ConversionStatus.Skipped, [], row.Message);
    internal static bool IsLooseAudio(string path) => LooseAudioExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    internal static bool IsZip(string path) => Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase);
    private static bool IsSupportedInput(string path) => IsLooseAudio(path) || IsZip(path);
    private static void CheckScope(string path)
    {
        if (path.Split(Path.DirectorySeparatorChar).Any(InputSelection.IsExcludedFolder))
            throw new IOException("Recovery and Damaged folders cannot be used for media adjustments: " + path);
    }
    private static bool IsItemError(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException
        or NotSupportedException or TimeoutException or ArgumentException or System.ComponentModel.Win32Exception or SharpCompress.Common.ArchiveException;
    private static Task<string> HashAsync(string path, CancellationToken token)
    {
        if (RunSession.CheckPlainPath(path) is not { } attributes || (attributes & FileAttributes.Directory) != 0)
            throw new IOException("Audio or companion file is missing: " + path);
        return RecoveryFingerprint.HashFileAsync(path, Verification, token);
    }

    private static void Report(IProgress<ConversionProgress>? progress, Stopwatch clock, int total, int completed,
        string message, string? source = null, string? label = null, int percent = 0) =>
        progress?.Report(new(percent, total == 0 ? 100 : completed * 100 / total, total, completed,
            message, clock.Elapsed.ToString(@"hh\:mm\:ss"))
            { ActivitySource = source, ActivityLabel = label, ActivityDetail = source == null ? null : message, ShowInActivity = source != null });
}
