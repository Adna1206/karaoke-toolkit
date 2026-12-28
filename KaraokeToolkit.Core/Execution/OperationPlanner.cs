using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Audio;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.FileOperations.Flattening;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;
using KaraokeToolkit.Core.Reporting;
using KaraokeToolkit.Core.Recovery;
using SharpCompress.Archives.Zip;
using KaraokeToolkit.Core.FileOperations.AlphabeticalGrouping;
using KaraokeToolkit.Core.Audio.Adjustment;

namespace KaraokeToolkit.Core.Execution;

/// <summary>Read-only scope/output planning. A plan is a snapshot, not an integrity or encoding guarantee.</summary>
public sealed class OperationPlanner
{
    /// <summary>Inspects operation scope, proposed destinations and conflicts without publishing changes.</summary>
    /// <remarks>Reserves folders only while inspecting them. Later execution checks them again.</remarks>
    public Task<ExecutionResult> PlanAsync(OperationRequest request, CancellationToken token = default)
        => PlanCoreAsync(request, false, token);

    /// <summary>Plan a recipe step using its folder transaction and conflict policy.</summary>
    public Task<ExecutionResult> PlanRecipeStepAsync(OperationRequest request, CancellationToken token = default) =>
        PlanCoreAsync(request, true, token);

    private static async Task<ExecutionResult> PlanCoreAsync(OperationRequest request, bool recipeStep, CancellationToken token)
    {
        if (!string.IsNullOrEmpty(request.OutputFolder) && Path.IsPathFullyQualified(request.OutputFolder))
            request = request with { OutputFolder = SharedStorage.FullPath(request.OutputFolder) };
        FileToolExecution.ValidateOptions(request);
        token.ThrowIfCancellationRequested();
        // Validation and tag previews already own their folders for the whole read.
        if (request.OperationId is OperationId.TagKaraoke or OperationId.PreviewTags or OperationId.ValidateKaraoke)
            return await new OperationExecutionService().ExecuteAsync(request with
            {
                OperationId = request.OperationId == OperationId.TagKaraoke ? OperationId.PreviewTags : request.OperationId
            }, null, token);
        if (request.OperationId is OperationId.NormalizeAudioGain or OperationId.ChangeAudioKey)
            OperationExecutionService.ValidateAudioRequest(request);
        using var folders = OperationFolderLease.Acquire(OperationFolderAccess.Folders(request), readOnly: true);
        return await PlanReservedAsync(request, recipeStep, token);
    }

    // Conversion execution preflights output collisions without reacquiring its own folders.
    internal static async Task<ExecutionResult> PlanReservedAsync(OperationRequest request, bool recipeStep, CancellationToken token)
    {
        bool renamePlan = !recipeStep && FileToolExecution.UsesRenamePlan(request);
        if (request.OperationId == OperationId.GroupByTrackId)
            return TrackGroupingExecution.PlanReport(request, token);
        if (request.OperationId is OperationId.NormalizeAudioGain or OperationId.ChangeAudioKey)
        {
            var plan = await OperationExecutionService.PlanAudioGainAsync(new AudioGainService(), request, null, token);
            bool key = request.OperationId == OperationId.ChangeAudioKey;
            var audioEntries = plan.Rows.Select(row => new ReportEntry(row.Source, row.Status.ToString(),
                key ? DescribeKey(row) : DescribeGain(row), AudioGainService.Outputs(row))).ToArray();
            return new(new(key ? "Change Audio Key" : "Normalize Audio Gain", DateTimeOffset.Now, false, audioEntries)
                { ReportType = key ? "Audio Key Preview" : "Audio Gain Preview" },
                audioEntries.Length, plan.Rows.Any(row => row.Status == AudioGainStatus.Blocked))
                { AudioGainPreview = key ? null : plan.Rows, AudioKeyPreview = key ? plan.Rows : null };
        }
        var operation = OperationCatalog.Get(request.OperationId);
        if (!operation.CanRunUnattended) throw new NotSupportedException("This operation has no file plan.");
        if (request.Inputs.Count == 0) throw new ArgumentException("Select at least one input.");
        if (!string.IsNullOrEmpty(request.OutputFolder) && !operation.IsConversion)
            throw new ArgumentException("This operation has no output-folder option.");
        token.ThrowIfCancellationRequested();
        if (!string.IsNullOrEmpty(request.OutputFolder) && request.Inputs.Select(SharedStorage.FullPath).Any(p => Directory.Exists(p) && RunSession.Within(p, request.OutputFolder)))
            throw new ArgumentException("The output folder must be outside selected input folders.");
        if (request.OperationId == OperationId.QuarantineInvalid)
            return await OperationExecutionService.QuarantineReservedAsync(request.Inputs, request.Options.RecurseFolders, null, token, dryRun: true);
        var entries = new List<ReportEntry>();
        if (request.OperationId is OperationId.OrganizeFiles or OperationId.OrganizeFolders)
        {
            var plan = await new AlphabeticalOrganizer().PlanAsync(request.Inputs,
                request.OperationId == OperationId.OrganizeFiles ? AlphabeticalOrganizeScope.Files : AlphabeticalOrganizeScope.Folders,
                token, request.IgnoreLeadingThe, request.AlphabeticalTrackIdSeparator);
            entries.AddRange(plan.Items.Select(item => new ReportEntry(item.Source,
                item.CanApply ? "Planned" : "Blocked", item.Issue ?? "Planned move.", [item.Destination])));
        }
        else if (request.OperationId is OperationId.FlattenOneLayer or OperationId.FlattenAllLayers)
        {
            var plan = await new FolderFlatteningService().PlanAsync(request.Inputs, FileToolExecution.FlattenDepth(request), token);
            entries.AddRange(plan.Moves.Select(move => new ReportEntry(move.Source, "Planned", "Planned move.", [move.Destination])));
            entries.AddRange(plan.FoldersToRemove(FileToolExecution.FlattenGroups(plan))
                .Select(folder => new ReportEntry(folder, "Planned", "Remove if empty after the moves.", [])));
            entries.AddRange(plan.Issues.Select(issue => new ReportEntry(issue.Source, "Skipped", issue.Message, issue.Outputs)));
        }
        else if (renamePlan)
        {
            var plan = await new FilenameRenameService().PlanAsync(FileToolExecution.RenameRequest(request), token);
            entries.AddRange(FileToolExecution.DescribeRenames(plan.Items));
        }
        else if (request.OperationId == OperationId.GroupByDiscId)
        {
            var plan = await FileToolExecution.PlanDiscAsync(FileToolExecution.DiscRequest(request), token);
            entries.AddRange(FileToolExecution.DescribeRenames(plan.Items));
        }
        else if (request.OperationId == OperationId.RestoreQuarantined)
            foreach (string path in request.Inputs)
                entries.Add(new(path, "Planned", "Restore quarantined group", new QuarantineService().PlanRestore(path)));
        else
        {
            var conversion = new ConversionRequest(request.OperationId, ".", request.Options) { OutputFolder = request.OutputFolder };
            conversion.Validate();
            var plans = InputSelection.Plan(request.OperationId, request.Inputs, request.Options.RecurseFolders, token);
            if (!string.IsNullOrEmpty(request.OutputFolder) && request.Options.AutoCreateCueText && plans.Count > 1 &&
                request.OperationId is not (OperationId.ArchiveToZip or OperationId.RepackZip or OperationId.KaraokeToVideo or OperationId.KmaToMp3G))
                throw new ArgumentException("Multiple source folders sharing one output folder require --no-cue-text. Generate one listing afterward with create-cue-and-text-files.");
            foreach (var batch in plans)
            foreach (string source in batch.Sources)
            {
                token.ThrowIfCancellationRequested();
                if (OperationCapabilities.RenamesFilenames(request.OperationId))
                {
                    var renamed = await FilenameCleanup.PlanAsync(source, request.OperationId, request.Options, token);
                    entries.Add(new(source, "Planned", renamed.Message, renamed.Outputs)); continue;
                }
                string destination = string.IsNullOrEmpty(request.OutputFolder) ? batch.Folder : request.OutputFolder;
                string stem = Path.Combine(destination, Path.GetFileNameWithoutExtension(source));
                string[] outputs = request.OperationId switch
                {
                    OperationId.ZipToAudioG => await ZipOutputsAsync(source, stem, token),
                    OperationId.CreateCueAndTextFiles => MetadataOutputs(source, request.Options),
                    _ => ConversionOutputNames.Known(source, conversion)
                };
                string message = request.Options.DeleteOldFiles && request.OperationId is not (OperationId.KaraokeToVideo or OperationId.KmaToMp3G)
                    ? "Publish verified outputs, then remove replaced source media." : "Publish outputs; preserve source media.";
                if (request.Options.AutoCreateCueText && request.OperationId != OperationId.KmaToMp3G)
                    message += " CUE/TXT may also be generated where applicable.";
                entries.Add(new(source, "Planned", message + " Encoding/content checks occur during execution.", outputs));
            }
        }
        if (renamePlan || request.OperationId is OperationId.GroupByDiscId or OperationId.FlattenOneLayer or OperationId.FlattenAllLayers)
            return new(new(operation.Identifier, DateTimeOffset.Now, false, entries) { ReportType = "Dry Run Report" }, entries.Count, false);
        var duplicates = entries.SelectMany(e => e.Outputs.Where(p => !InputSelection.Paths.Equals(p, e.Source)))
            .GroupBy(p => p, InputSelection.Paths).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(InputSelection.Paths);
        entries = entries.Select(e =>
        {
            bool exists = !OperationCapabilities.RenamesFilenames(request.OperationId) && e.Outputs.Any(p => !InputSelection.Paths.Equals(p, e.Source) && (File.Exists(p) || Directory.Exists(p)));
            if (e.Outputs.Any(duplicates.Contains)) return e with { Status = "Blocked", Message = "Multiple inputs target the same output." };
            if (exists) return e with { Status = request.OverwritePolicy == OverwritePolicy.Fail ? "Blocked" : "Planned", Message = e.Message + " Existing outputs: " + request.OverwritePolicy + "." };
            return e;
        }).ToList();
        return new(new(operation.Identifier, DateTimeOffset.Now, false, entries) { ReportType = "Dry Run Report" }, entries.Count, entries.Any(e => e.Status == "Blocked"));
    }

    private static string DescribeGain(AudioGainRow row)
    {
        static string Level(double? value, string unit) => value is double level ? FormattableString.Invariant($"{level:0.00} {unit}") : "—";
        return $"{Level(row.CurrentLufs, "LUFS")} → {Level(row.EstimatedLufs, "LUFS")}, " +
            $"{Level(row.CurrentPeakDbtp, "dBTP")} → {Level(row.EstimatedPeakDbtp, "dBTP")}, " +
            $"gain {Level(row.GainDb, "dB")}. {row.Message}";
    }

    private static string DescribeKey(AudioGainRow row) => row.Semitones is int shift
        ? FormattableString.Invariant($"Key shift {shift:+0;-0;0} semitones. {row.Message}") : row.Message;

    private static async Task<string[]> ZipOutputsAsync(string source, string stem, CancellationToken token)
    {
        await using var archive = await ZipArchive.OpenAsyncArchive(source, cancellationToken: token);
        var audio = await archive.EntriesAsync.Where(e => !e.IsDirectory &&
            KaraokeArchive.AudioExtensions.Contains(Path.GetExtension(e.Key!), StringComparer.OrdinalIgnoreCase)).ToArrayAsync(token);
        if (audio.Length != 1) throw new InvalidDataException("Expected one audio member in the ZIP.");
        return [stem + Path.GetExtension(audio[0].Key!).ToLowerInvariant(), stem + ".cdg"];
    }

    private static string[] MetadataOutputs(string folder, ConversionOptions options)
    {
        var extensions = Directory.GetFiles(folder).Select(p => Path.GetExtension(p).ToLowerInvariant()).ToArray();
        if (!extensions.Any(e => e is ".bin" or ".cdg" or ".zip")) return [];
        string name = MetadataFileNames.FolderName(folder);
        string text = Path.Combine(folder, MetadataFileNames.Resolve(options.TrackListingName, name, ".txt"));
        return extensions.Contains(".bin")
            ? [Path.Combine(folder, MetadataFileNames.Resolve(options.CueSheetName, name, ".cue")), text] : [text];
    }
}
