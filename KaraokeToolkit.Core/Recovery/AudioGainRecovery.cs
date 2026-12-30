using KaraokeToolkit.Core.Audio;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Audio.Adjustment;
using KaraokeToolkit.Core.Video;

namespace KaraokeToolkit.Core.Recovery;

internal static class AudioGainRecovery
{
    internal static void Validate(WorkflowData data)
    {
        bool key = data.OperationId == OperationId.ChangeAudioKey;
        bool videoOnly = data.OperationId == OperationId.ChangeVideoTempo;
        bool tempo = videoOnly || data.OperationId == OperationId.ChangeAudioTempo;
        if (data.OperationId is not (OperationId.NormalizeAudioGain or OperationId.ChangeAudioKey or
                OperationId.ChangeAudioTempo or OperationId.ChangeVideoTempo) ||
            key != (data.KeyOptions != null) || tempo != (data.TempoOptions != null) ||
            !key && !tempo && (data.NameAdjustedCopies != data.GainUseInputFolders || data.GainDeleteOriginals) ||
            data.LabelKeyInCopyNames && (!key || !data.NameAdjustedCopies) ||
            (data.GainUseInputFolders || data.GainDeleteOriginals) && !data.NameAdjustedCopies ||
            data.GainItems is not { Length: > 0 } items || data.GainRows is not { } rows || rows.Length != items.Length ||
            data.GainOptions == null || data.GainResults == null || data.VerificationMode != RecoveryVerificationMode.XxHash128 ||
            !Enum.IsDefined(data.GainPolicy))
            throw new IOException("Invalid audio gain checkpoint.");
        data.GainOptions.Validate();
        data.KeyOptions?.Validate();
        data.TempoOptions?.Validate();
        var sources = new HashSet<string>(InputSelection.Paths);
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var originals = items.SelectMany(item => AudioGainService.OriginalsToRemove(item, true))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        string root = data.Roots[0];
        string commonSuffix = data.NameAdjustedCopies ? AudioAdjustmentNames.Suffix(data.KeyOptions, data.TempoOptions, data.LabelKeyInCopyNames) : "";
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var item = items[i];
            if (!Path.IsPathFullyQualified(item.Source) || !InputSelection.Paths.Equals(row.Source, item.Source) || !sources.Add(item.Source))
                throw new IOException("Invalid saved audio gain source.");
            if (!AudioGainService.CanApply(row)) continue;
            string? folder = Path.GetDirectoryName(item.Source);
            // A peak correction during encoding can change GainDb after the name was approved.
            string suffix = commonSuffix;
            if (!key && !tempo && data.GainUseInputFolders)
            {
                if (AudioGainService.PlannedGain(data.GainOptions, item.Measurement).Gain is not double planned)
                    throw new IOException("Missing saved gain measurement.");
                suffix = AudioAdjustmentNames.GainSuffix(planned);
            }
            string destination = data.GainUseInputFolders ? folder! : root;
            bool video = VideoTempoMedia.IsSupportedPath(item.Source);
            bool videoKey = key && video;
            string outputName = AudioAdjustmentNames.FileName(item.Source, suffix);
            if (row.ExportVideo)
            {
                if (video || data.OperationId != OperationId.ChangeAudioTempo || data.TempoOptions?.VideoFallback is not { } settings)
                    throw new IOException("Invalid saved tempo video export.");
                outputName = Path.ChangeExtension(outputName, VideoOptions.Extension(settings.VideoContainer));
            }
            if (folder == null || !data.NameAdjustedCopies && InputSelection.Paths.Equals(folder, root) ||
                !data.Roots.Contains(folder, InputSelection.Paths) ||
                videoOnly && !video ||
                !(tempo && video) && (
                    !videoKey && !AudioGainService.Extensions.Contains(Path.GetExtension(item.Source), StringComparer.OrdinalIgnoreCase) ||
                    item.Measurement is not { DurationUs: > 0 }) ||
                !RecoveryFingerprint.IsValid(item.SourceHash ?? "", data.VerificationMode) ||
                !InputSelection.Paths.Equals(row.Output, Path.Combine(destination, outputName)))
                throw new IOException("Invalid saved audio gain output.");
            bool validAdjustment = data.OperationId switch
            {
                OperationId.ChangeVideoTempo or OperationId.ChangeAudioTempo when video => ValidVideoTempo(data, item, row),
                OperationId.ChangeAudioTempo => row.VideoTiming == null && ValidTempo(data, item, row),
                OperationId.ChangeAudioKey => row.VideoTiming == null && row.Timing == null && row.GainDb == null &&
                    item.Measurement!.Samples > 0 && row.Semitones is not (null or 0) && row.Semitones == data.KeyOptions!.Semitones &&
                    (!videoKey || data.LabelKeyInCopyNames && item.Graphics == null && item.Measurement.HasSignal == true && row.SourceDuration > TimeSpan.Zero),
                _ => row.VideoTiming == null && row.Timing == null && row.Semitones == null &&
                    row.GainDb is double gain && double.IsFinite(gain)
            };
            if (data.GainPolicy == OverwritePolicy.Ask && item.ApprovedTargets != null && !ValidTargets(data, item, row))
                throw new IOException("Invalid saved output conflict.");
            if (!validAdjustment) throw new IOException("Invalid saved audio adjustment.");
            if (item.Graphics == null ? row.GraphicsOutput != null : AudioGainService.IsZip(item.Source) ||
                !InputSelection.Paths.Equals(Path.GetDirectoryName(item.Graphics), folder) ||
                !Path.GetExtension(item.Graphics).Equals(".cdg", StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileNameWithoutExtension(item.Source).Equals(Path.GetFileNameWithoutExtension(item.Graphics), StringComparison.OrdinalIgnoreCase) ||
                !RecoveryFingerprint.IsValid(item.GraphicsHash ?? "", data.VerificationMode) ||
                (row.ExportVideo ? row.GraphicsOutput != null : !InputSelection.Paths.Equals(row.GraphicsOutput,
                    Path.Combine(destination, AudioAdjustmentNames.FileName(item.Graphics, suffix, item.Source)))))
                throw new IOException("Invalid saved audio gain companion.");
            if (AudioGainService.Outputs(row).Any(output => originals.Contains(output) || !destinations.Add(output)))
                throw new IOException("Duplicate saved audio gain output.");
        }
        var current = rows.SingleOrDefault(row => InputSelection.Paths.Equals(row.Source, data.GainCurrent));
        if (data.GainResults.Any(pair => !sources.Contains(pair.Key) || !InputSelection.Paths.Equals(pair.Key, pair.Value.Source) ||
                pair.Value.Outputs.Any(path => !destinations.Contains(path))) ||
            data.GainCurrent != null && (current == null || !AudioGainService.CanApply(current)) ||
            data.GainPendingDeletion && (current == null || !UsesSeparateRetirement(data, current) ||
                data.GainResults.ContainsKey(current.Source) || !HasOutputReceipt(data, current)) ||
            data.Workspace != null && (current == null ||
                !InputSelection.Paths.Equals(Path.GetDirectoryName(data.Workspace), Path.GetDirectoryName(current.Output)) &&
                (!IsRetirementWorkspace(data, current) || !HasOutputReceipt(data, current) ||
                    !data.GainPendingDeletion && !data.GainResults.ContainsKey(current.Source))))
            throw new IOException("Invalid audio gain publication checkpoint.");
        data.GainResults = new(data.GainResults, InputSelection.Paths);
    }

    private static bool ValidTempo(WorkflowData data, AudioGainItem item, AudioGainRow row)
    {
        var options = data.TempoOptions!;
        if (row.ExportVideo)
            return row is { Status: AudioGainStatus.Ready, Semitones: null, GainDb: null, GraphicsOutput: null } &&
                row.Timing is { TempoPercent: not 100 } saved && saved.TempoPercent == options.TempoPercent &&
                item.Measurement is { Samples: > 0, HasSignal: not null } && item.SlotHash == null &&
                (item.Graphics == null) == AudioGainService.IsZip(item.Source) && ValidTempoTargets(data, item, row);
        if (row.Semitones != null || row.GainDb != null || row.Timing is not { } timing ||
            item.Measurement is not { Samples: > 0, HasSignal: not null } ||
            !RecoveryFingerprint.IsValid(item.SlotHash ?? "", RecoveryVerificationMode.Sha256) ||
            (item.Graphics == null) != AudioGainService.IsZip(item.Source) ||
            timing.TempoPercent == 100 || timing.TempoPercent != options.TempoPercent ||
            timing.InputPacketCount <= 0 || timing.OutputPacketCount != decimal.Ceiling(timing.InputPacketCount * 100m / options.TempoPercent) ||
            timing.CommandCount < 0 || timing.CommandCount > Math.Min(timing.InputPacketCount, timing.OutputPacketCount) ||
            timing.MaximumSupportedTempoPercent is < 100 or > 200 || string.IsNullOrWhiteSpace(timing.AudioFormat) ||
            timing.WorstEarlyMilliseconds is not decimal early || timing.WorstLateMilliseconds is not decimal late ||
            timing.MinimumWorstShiftMilliseconds is not decimal minimum || minimum < 0 || early < 0 || late < 0)
            return false;
        // The saved decimal minimum may round down to the exact tolerance boundary.
        // Staging repeats the scheduler's exact rational comparison before encoding.
        if (timing.UsedCatchUp ? !options.AllowCatchUp || early != 0 || late > options.MaximumDelayMilliseconds ||
                minimum < options.ToleranceMilliseconds || row.Status != AudioGainStatus.Limited :
                Math.Max(early, late) != minimum || minimum > options.ToleranceMilliseconds || row.Status != AudioGainStatus.Ready)
            return false;
        return ValidTempoTargets(data, item, row);
    }

    private static bool ValidVideoTempo(WorkflowData data, AudioGainItem item, AudioGainRow row) =>
        data.TempoOptions is { TempoPercent: not 100 } options &&
        row is { Status: AudioGainStatus.Ready, Semitones: null, GainDb: null, Timing: null, GraphicsOutput: null } &&
        item is { Graphics: null, GraphicsHash: null, SlotHash: null } &&
        row.VideoTiming is { } timing && timing.TempoPercent == options.TempoPercent &&
        row.SourceDuration is { Ticks: > 0 } duration && duration.Ticks <= TimeSpan.MaxValue.Ticks / 2 &&
        timing.OutputDuration == AudioGainService.ScaleVideoDuration(duration, options.TempoPercent) &&
        ValidTempoTargets(data, item, row);

    private static bool ValidTempoTargets(WorkflowData data, AudioGainItem item, AudioGainRow row) =>
        data.GainPolicy == OverwritePolicy.Replace ? ValidTargets(data, item, row)
            : data.GainPolicy == OverwritePolicy.Ask || item.ApprovedTargets == null;

    private static bool ValidTargets(WorkflowData data, AudioGainItem item, AudioGainRow row) =>
        item.ApprovedTargets is { } targets && targets.Length == AudioGainService.Outputs(row).Length &&
        targets.All(hash => hash == null || RecoveryFingerprint.IsValid(hash, data.VerificationMode));

    internal static bool DeletesOriginals(WorkflowData data, AudioGainRow row) =>
        data.GainDeleteOriginals && !row.ExportVideo;

    internal static bool UsesSeparateRetirement(WorkflowData data, AudioGainRow row) =>
        DeletesOriginals(data, row) && !InputSelection.Paths.Equals(Path.GetDirectoryName(row.Source), Path.GetDirectoryName(row.Output));

    internal static bool IsRetirementWorkspace(WorkflowData data, AudioGainRow row) =>
        data.Workspace != null && UsesSeparateRetirement(data, row) &&
        InputSelection.Paths.Equals(Path.GetDirectoryName(row.Source), Path.GetDirectoryName(data.Workspace));

    private static bool HasOutputReceipt(WorkflowData data, AudioGainRow row) =>
        AudioGainService.Outputs(row).Length > 0 && AudioGainService.Outputs(row).All(path =>
            data.Expected.TryGetValue(path, out string? hash) && RecoveryFingerprint.IsValid(hash, data.VerificationMode));

    /// <summary>Holds the destination lease while the verified receipts authorize source retirement.</summary>
    internal static FileStream VerifyPublishedOutputs(WorkflowData data, AudioGainRow row)
    {
        var outputs = AudioGainService.Outputs(row);
        if (!HasOutputReceipt(data, row)) throw new IOException("The adjusted files have no saved publication receipt.");
        string destination = Path.GetDirectoryName(row.Output!)!;
        RunSession.CheckPlainPath(destination);
        var lease = FileTransaction.AcquireLease(destination);
        try
        {
            foreach (string output in outputs)
            {
                var attributes = RunSession.CheckPlainPath(output);
                if (attributes == null || (attributes & FileAttributes.Directory) != 0 ||
                    RecoveryFingerprint.Hash(output, data.VerificationMode) != data.Expected[output])
                    throw new IOException("An adjusted file changed before its original could be removed: " + output);
            }
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    internal static void ValidateTransaction(WorkflowData data, TransactionJournal journal, bool retiring = false)
    {
        int index = Array.FindIndex(data.GainRows!, r => InputSelection.Paths.Equals(r.Source, data.GainCurrent));
        var row = data.GainRows![index];
        string?[] names = retiring ? [] : AudioGainService.Outputs(row).Select(Path.GetFileName).ToArray();
        var item = data.GainItems![index];
        var originals = AudioGainService.OriginalsToRemove(item,
                DeletesOriginals(data, row) && (retiring || !UsesSeparateRetirement(data, row)))
            .ToDictionary(path => Path.GetFileName(path), path => InputSelection.Paths.Equals(path, item.Source)
                ? item.SourceHash : item.GraphicsHash, InputSelection.Paths);
        bool canReplace = data.GainPolicy == OverwritePolicy.Replace ||
            data.GainPolicy == OverwritePolicy.Ask && item.ApprovedTargets != null;
        if (journal.DestinationSubfolder != null || journal.Outputs == null || !journal.Outputs.Select(o => o?.Name).SequenceEqual(names, InputSelection.Paths) ||
            journal.Backups == null || journal.Backups.Any(b => b == null || !originals.ContainsKey(b.Name) &&
                (!canReplace || !names.Contains(b.Name, InputSelection.Paths))) ||
            originals.Any(original => !journal.Backups.Any(b => InputSelection.Paths.Equals(b.Name, original.Key) && b.Hash == original.Value)))
            throw new IOException("Interrupted publication differs from the saved audio gain plan.");
        if (journal.VerificationMode != data.VerificationMode.ToString())
            throw new IOException("Interrupted publication differs from the approved verification mode.");
        if (!retiring && item.ApprovedTargets is { } hashes)
        {
            var expected = names.Select((name, i) => (Name: name!, Hash: hashes[i]))
                .Where(target => target.Hash != null).ToDictionary(target => target.Name, target => target.Hash, InputSelection.Paths);
            var replaced = journal.Backups.Where(backup => !originals.ContainsKey(backup.Name)).ToArray();
            if (replaced.Length != expected.Count ||
                replaced.Any(backup => !expected.TryGetValue(backup.Name, out string? hash) || hash != backup.Hash))
                throw new IOException("A transaction backup differs from the approved replacement.");
        }
    }
}
