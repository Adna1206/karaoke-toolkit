using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Audio;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.FileOperations.Flattening;
using KaraokeToolkit.Core.FileOperations.DiscGrouping;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Reporting;
using KaraokeToolkit.Core.Tagging;
using KaraokeToolkit.Core.Validation;
using KaraokeToolkit.Core.Recipes;
using Action = KaraokeToolkit.Core.Execution.OperationId;
using KaraokeToolkit.Core.FileOperations.AlphabeticalGrouping;
using KaraokeToolkit.Core.Audio.Adjustment;

namespace KaraokeToolkit.Core.Execution;

public sealed record ExecutionResult(CompletionReport Report, int Found, bool HasIssues)
{
    public IReadOnlyList<TaggingPlanItem>? TagPreview { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AudioGainRow>? AudioGainPreview { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AudioGainRow>? AudioKeyPreview { get; init; }
}

/// <summary>Executes a typed operation without requiring a desktop UI or reading its preferences.</summary>
public interface IOperationExecutor
{
    Task<ExecutionResult> ExecuteAsync(OperationRequest request, IProgress<ConversionProgress>? progress, CancellationToken token);
}

/// <summary>Reusable unattended adapters to existing engines. Processing, verification and
/// transactions remain in those engines. Physical capture uses its typed disc request.</summary>
public sealed partial class OperationExecutionService(RecoveryStore? recovery = null) : IOperationExecutor
{
    private readonly RecoveryStore recovery = recovery ?? new();
    private OperationFolderAccess FolderAccess => new(this.recovery);

    /// <summary>Validates unattended policy and dispatches a request to its Core processing engine.</summary>
    /// <remarks>Rejects Ask and unsupported unattended operations. Results contain operation findings and
    /// per-item failures; invalid requests and blocked recovery can throw before execution begins.</remarks>
    public async Task<ExecutionResult> ExecuteAsync(OperationRequest request, IProgress<ConversionProgress>? progress = null, CancellationToken token = default)
    {
        if (!string.IsNullOrEmpty(request.OutputFolder) && Path.IsPathFullyQualified(request.OutputFolder))
            request = request with { OutputFolder = SharedStorage.FullPath(request.OutputFolder) };
        FileToolExecution.ValidateOptions(request);
        token.ThrowIfCancellationRequested();
        var operation = OperationCatalog.Get(request.OperationId);
        if (!operation.CanRunUnattended)
            throw new NotSupportedException("This operation has no unattended execution contract: " + request.OperationId);
        if (request.OperationId == Action.GroupByTrackId)
            return await ExecuteGroupingAsync(request, null, progress, token);
        if (request.OperationId is Action.NormalizeAudioGain or Action.ChangeAudioKey)
        {
            ValidateAudioRequest(request);
            using var audioFolders = await FolderAccess.RequireAsync(request, token);
            var service = new AudioGainService(recovery);
            var analyze = progress == null ? null : new SelectionConversionService.InlineProgress(p =>
                progress.Report(p with { TotalPercent = p.TotalPercent / 2 }));
            var apply = progress == null ? null : new SelectionConversionService.InlineProgress(p =>
                progress.Report(p with { TotalPercent = 50 + p.TotalPercent / 2 }));
            var plan = await PlanAudioGainAsync(service, request, analyze, token);
            var applied = await service.ApplyAsync(plan, apply, token);
            bool key = request.OperationId == Action.ChangeAudioKey;
            var audioResult = FromConversion(key ? "Change Audio Key" : "Normalize Audio Gain", applied);
            return audioResult with
            {
                Report = audioResult.Report with { ReportType = key ? "Audio Key Report" : "Audio Gain Report" },
                AudioGainPreview = key ? null : plan.Rows, AudioKeyPreview = key ? plan.Rows : null
            };
        }
        if (!Enum.IsDefined(request.CheckTiming))
            throw new ArgumentException("Unknown file check timing.");
        if (request.RecoveryVerification != RecoveryVerificationMode.Sha256 &&
            !OperationCapabilities.SupportsRecoveryVerification(request.OperationId))
            throw new ArgumentException("This operation does not support a recovery verification override.");
        if (request.CheckTiming != FileCheckTiming.BeforeBatch && !OperationCapabilities.SupportsFileCheckTiming(request.OperationId))
            throw new ArgumentException("This operation does not support a file check timing override.");
        if (!request.SaveResumableRun && !OperationCapabilities.SupportsBatchContinuation(request.OperationId))
            throw new ArgumentException("This operation does not support a batch continuation override.");
        if (request.OverwritePolicy == OverwritePolicy.Ask || !Enum.IsDefined(request.OverwritePolicy))
            throw new ArgumentException("Headless execution requires overwrite fail, skip or replace.");
        if (!string.IsNullOrEmpty(request.OutputFolder) && !operation.IsConversion)
            throw new ArgumentException("This operation has no output-folder option.");
        new ConversionRequest(operation.IsConversion ? operation.Id : Action.AudioGToZip, ".", request.Options) { OutputFolder = request.OutputFolder }.Validate();
        if (request.Inputs.Count == 0) throw new ArgumentException("At least one input is required.");
        var inputs = request.Inputs.Select(p => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(p))).Distinct(InputSelection.Paths).ToArray();
        foreach (string path in inputs)
        {
            token.ThrowIfCancellationRequested();
            RunSession.CheckPlainPath(path);
            if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("Input does not exist: " + path);
            if (operation.RequiresFolders && !Directory.Exists(path)) throw new ArgumentException("This operation requires folder inputs: " + path);
        }
        if (!string.IsNullOrEmpty(request.OutputFolder) &&
            inputs.Any(p => Directory.Exists(p) && RunSession.Within(p, request.OutputFolder)))
            throw new ArgumentException("The output folder must be outside selected input folders.");
        using var folders = await FolderAccess.RequireAsync(request with { Inputs = inputs }, token);
        if (operation.Id == Action.QuarantineInvalid)
            return await QuarantineReservedAsync(inputs, request.Options.RecurseFolders, progress, token, dryRun: false);
        if (!string.IsNullOrEmpty(request.OutputFolder))
        {
            // Without recursive inputs, also check for unindexed journals below the output.
            if (!request.Options.RecurseFolders && recovery.FindOverlapping([request.OutputFolder], true, token).Count > 0)
                throw new IOException("Recover interrupted work in the output folder first.");
            var plan = await OperationPlanner.PlanReservedAsync(request, recipeStep: false, token);
            if (plan.HasIssues) throw new IOException("Output plan has collisions. Run with --dry-run to inspect it.");
        }
        if (operation.Id == Action.ValidateKaraoke)
        {
            var validation = await new ValidationService().ScanAsync(inputs, request.Options.RecurseFolders, progress, token);
            return new(CompletionReport.FromValidation(validation), validation.Findings.Count, validation.Findings.Any(f => f.Status != ValidationStatus.Valid));
        }
        if (operation.Id == Action.PreviewTags)
        {
            var tagPlan = await new KaraokeTaggingService(recovery).PlanAsync(inputs, request.TaggingPattern, request.Options.RecurseFolders, token);
            return new(new("Preview Karaoke Tags", DateTimeOffset.Now, false,
                tagPlan.Select(p => new ReportEntry(p.Path, p.CanApply ? "Ready" : "Skipped", p.Error ?? "Tags parsed; no files changed.", [])).ToArray())
                { ReportType = "Tag Preview Report" }, tagPlan.Count, tagPlan.Any(p => !p.CanApply)) { TagPreview = tagPlan };
        }
        ConversionResult result;
        bool renamePlan = FileToolExecution.UsesRenamePlan(request);
        if (operation.IsConversion && !renamePlan)
            result = await new SelectionConversionService(recovery).RunAsync(new(operation.Id, inputs, request.Options, request.OverwritePolicy)
                { ValidateBeforeConversion = request.ValidateBeforeConversion, OutputFolder = request.OutputFolder,
                    ContinueBatchAfterRecovery = request.SaveResumableRun, CheckTiming = request.CheckTiming,
                    RecoveryVerification = request.RecoveryVerification }, progress, token);
        else if (operation.Id == Action.TagKaraoke)
        {
            var service = new KaraokeTaggingService(recovery);
            var tagPlan = await service.PlanAsync(inputs, request.TaggingPattern, request.Options.RecurseFolders, token);
            var applied = await service.ApplyAsync(tagPlan.Where(p => p.CanApply).ToArray(), request.Tagging, request.Options, progress, token,
                continueBatchAfterRecovery: request.SaveResumableRun, verificationMode: request.RecoveryVerification);
            var rejected = tagPlan.Where(p => !p.CanApply).Select(p => new ConversionFileResult(p.Path,
                Path.GetExtension(p.Path).ToLowerInvariant() is ".bin" or ".cdg" ? ConversionStatus.Skipped : ConversionStatus.Failed, [], p.Error ?? "Cannot tag this input."));
            result = applied with { Files = applied.Files.Concat(rejected).ToArray(), Found = tagPlan.Count };
        }
        else if (operation.Id is Action.OrganizeFiles or Action.OrganizeFolders)
        {
            var organizer = new AlphabeticalOrganizer(recovery);
            var scope = operation.Id == Action.OrganizeFiles ? AlphabeticalOrganizeScope.Files : AlphabeticalOrganizeScope.Folders;
            if (request.AlphabeticalTrackIdSeparator is { } separator)
            {
                var plan = await organizer.PlanAsync(inputs, scope, token, request.IgnoreLeadingThe, separator);
                result = await organizer.ApplyPlanAsync(inputs, scope, plan, progress, token, request.IgnoreLeadingThe,
                    request.RecoveryVerification, request.SaveResumableRun, request.CheckTiming, separator);
            }
            else
                result = await organizer.RunAsync(inputs, scope, progress, token,
                    request.IgnoreLeadingThe, request.RecoveryVerification, request.SaveResumableRun, request.CheckTiming);
        }
        else if (operation.Id is Action.FlattenOneLayer or Action.FlattenAllLayers)
        {
            var service = new FolderFlatteningService(recovery);
            var plan = await service.PlanAsync(inputs, FileToolExecution.FlattenDepth(request), token);
            var groups = FileToolExecution.FlattenGroups(plan);
            result = groups.Count == 0 && plan.FoldersToRemove(groups).Count == 0
                ? new(plan.Issues, false) { Found = plan.Issues.Count }
                : await service.ApplyPlanAsync(plan, groups, progress, token, request.RecoveryVerification,
                    request.SaveResumableRun, request.CheckTiming);
        }
        else if (renamePlan)
        {
            var service = new FilenameRenameService(recovery);
            var rename = FileToolExecution.RenameRequest(request with { Inputs = inputs });
            var plan = await service.PlanAsync(rename, token);
            result = plan.CanApply
                ? await service.ApplyAsync(rename, plan, request.RecoveryVerification, request.SaveResumableRun,
                    progress, token, request.CheckTiming, request.WriteRecoveryVerification ?? OperationCapabilities.DefaultFileWriteRecoveryVerification,
                    request.Options)
                : FileToolExecution.SkippedRenames(plan.Items);
        }
        else if (operation.Id == Action.GroupByDiscId)
        {
            var disc = FileToolExecution.DiscRequest(request with { Inputs = inputs });
            var plan = await FileToolExecution.PlanDiscAsync(disc, token);
            result = plan.Items.Any(item => item.Destination != null)
                ? await new DiscGroupingService(recovery).ApplyAsync(disc, plan, request.RecoveryVerification,
                    request.WriteRecoveryVerification ?? OperationCapabilities.DefaultFileWriteRecoveryVerification, request.SaveResumableRun,
                    request.CheckTiming, request.Options, progress, token)
                : FileToolExecution.SkippedRenames(plan.Items);
        }
        else if (operation.Id == Action.RestoreQuarantined)
        {
            var restored = new List<ConversionFileResult>();
            foreach (string manifest in inputs)
            {
                token.ThrowIfCancellationRequested();
                try { await new QuarantineService().RestoreAsync(manifest); restored.Add(new(manifest, ConversionStatus.Succeeded, [], "Files restored from manifest.")); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                { restored.Add(new(manifest, ConversionStatus.Failed, [], error.Message)); }
            }
            result = new(restored, false) { Found = inputs.Length };
        }
        else throw new NotSupportedException("No unattended executor is registered for " + operation.Id);
        return FromConversion(operation.Identifier, result);
    }

    public IReadOnlyList<RecoveryJob> FindRecovery(IEnumerable<string> folders)
    {
        var selection = folders.ToArray();
        var jobs = selection.Length > 0
            ? selection.SelectMany(folder => recovery.Find(Path.GetFullPath(folder))).DistinctBy(j => j.JournalPath, InputSelection.Paths)
            : recovery.Find();
        return jobs.Where(job => job.OperationId is not (Action.ChangeAudioTempo or Action.ChangeVideoTempo)).ToArray();
    }

    /// <summary>Resumes the saved conversion, tagging workflow or unattended recipe identified by a journal.</summary>
    /// <remarks>Uses persisted settings and progress rather than rebuilding a request from current preferences.</remarks>
    public async Task<ExecutionResult> ResumeAsync(string journal, IProgress<ConversionProgress>? progress = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var reservation = await RecoveryReservation.AcquireAsync(journal, token);
        if (reservation.Current == null)
            throw new ArgumentException("No available recovery job matches that journal. Use recovery-list first.");
        return await ResumeReservedAsync(reservation, progress, token);
    }

    /// <summary>Continue a job already reserved by the desktop chooser or unattended recovery.</summary>
    public async Task<ExecutionResult> ResumeReservedAsync(RecoveryReservation reservation,
        IProgress<ConversionProgress>? progress = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var job = reservation.Current ?? throw new IOException("The interrupted run is no longer available.");
        if (job.OperationId is Action.ChangeAudioTempo or Action.ChangeVideoTempo)
            throw new NotSupportedException("Resume this tempo change from the desktop application.");
        if (job.Problem != null) throw new IOException(job.Problem);
        if (job.Kind == RecoveryKind.FileMoves)
            return FromConversion("Recovery — " + job.Action, await Task.Run(() => WorkflowMoves.Resume(recovery, job, progress, token), token));
        if (job.Kind == RecoveryKind.TrackGrouping)
            return await Task.Run(() => TrackGroupingExecution.Resume(recovery, job, progress, token), token);
        if (job.Kind == RecoveryKind.AudioGain)
            return FromConversion("Recovery — " + job.Action, await new AudioGainService(recovery).ResumeAsync(job, progress, token));
        if (job.Kind == RecoveryKind.Recipe)
        {
            var recipe = RecipeRunner.ReadRecoveryRecipe(job);
            RequireUnattendedRecipe(recipe);
            return FromRecipe(recipe.Name, await new RecipeRunner(recovery: recovery).ResumeAsync(job, progress, token));
        }
        var result = job.Kind == RecoveryKind.Tagging
            ? await new KaraokeTaggingService(recovery).ResumeAsync(job, progress, token)
            : await new ConversionService(recovery).ResumeAsync(job, progress, token);
        return FromConversion("Recovery — " + job.Action, result);
    }

    internal static void ValidateAudioRequest(OperationRequest request)
    {
        bool key = request.OperationId == Action.ChangeAudioKey;
        if (key != (request.AudioKey != null))
            throw new ArgumentException(key ? "Specify audio key settings." : "Audio key settings require Change Audio Key.");
        if (key) request.AudioKey!.Validate();
        else request.AudioGain.Validate();
        if (request.Options.DeleteOldFiles || request.ValidateBeforeConversion || request.CheckTiming != FileCheckTiming.BeforeBatch ||
            request.RecoveryVerification != RecoveryVerificationMode.Sha256 || !request.SaveResumableRun)
            throw new ArgumentException("This audio operation uses its own copy, verification and recovery settings.");
        if (request.OverwritePolicy is not (OverwritePolicy.Fail or OverwritePolicy.Skip or OverwritePolicy.Replace))
            throw new ArgumentException("Choose overwrite fail, skip or replace for the output copies.");
        if (string.IsNullOrWhiteSpace(request.OutputFolder) || !Path.IsPathFullyQualified(request.OutputFolder) || !Directory.Exists(request.OutputFolder))
            throw new ArgumentException("Choose an existing absolute output folder.");
    }

    internal static async Task<AudioGainPlan> PlanAudioGainAsync(AudioGainService service, OperationRequest request,
        IProgress<ConversionProgress>? progress, CancellationToken token)
    {
        bool key = request.OperationId == Action.ChangeAudioKey;
        var scan = key ? await service.ScanKeyAsync(request.Inputs, request.Options.RecurseFolders, progress, token) :
            await service.ScanAsync(request.Inputs, request.Options.RecurseFolders, progress, token);
        return key ? service.PlanKey(scan, request.AudioKey!, request.OutputFolder, request.OverwritePolicy) :
            service.Plan(scan, request.AudioGain, request.OutputFolder, request.OverwritePolicy);
    }

    private static ExecutionResult FromConversion(string operation, ConversionResult result)
    {
        var report = CompletionReport.FromConversion(operation, result);
        if (operation == "TagKaraoke") report = report with { ReportType = "Tagging Report" };
        return new(report, result.Found, result.Failed > 0);
    }
}
