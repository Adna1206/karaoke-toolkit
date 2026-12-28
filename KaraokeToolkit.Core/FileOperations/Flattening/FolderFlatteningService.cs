using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.FileOperations.Flattening;

public enum FolderFlattenScope { OneLayer, AllLayers }

/// <summary>Flattens one directory layer or moves all descendant files into selected roots.</summary>
public sealed partial class FolderFlatteningService(RecoveryStore? recovery = null)
{
    private readonly RecoveryStore recovery = recovery ?? new();
    private static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public Task<ConversionResult> RunAsync(IEnumerable<string> folders,
        IProgress<ConversionProgress>? progress = null, CancellationToken token = default,
        FolderFlattenScope scope = FolderFlattenScope.OneLayer,
        RecoveryVerificationMode verificationMode = OperationCapabilities.DefaultFileMoveRecoveryVerification, bool saveResumableRun = true,
        FileCheckTiming timing = OperationCapabilities.DefaultFileMoveCheckTiming) =>
        Task.Run(() => Run(folders, progress, token, scope, verificationMode: verificationMode, saveResumableRun: saveResumableRun, timing: timing), token);

    private ConversionResult Run(IEnumerable<string> folders, IProgress<ConversionProgress>? progress, CancellationToken token,
        FolderFlattenScope scope,
        RecoveryVerificationMode verificationMode = OperationCapabilities.DefaultFileMoveRecoveryVerification, bool saveResumableRun = true,
        FileCheckTiming timing = OperationCapabilities.DefaultFileMoveCheckTiming)
    {
        var (roots, work) = CollectScope(folders, scope, token);
        if (token.IsCancellationRequested) return new([], true);
        progress?.Report(new(0, 0, 0, 0, "Preparing recovery for file moves…", "00:00:00") { IsIndeterminate = true });
        {
            var mode = WorkflowSession.Current.Value?.Data.VerificationMode ?? verificationMode;
            timing = WorkflowMoves.TimingForStandalone(timing);
            var plan = new List<WorkflowMoveGroup>();
            foreach (var item in work)
                if (item.Protected)
                    plan.Add(new() { Items = item.Entries.Append(item.Child).Select(p => new WorkflowMove(p, null, "protected")).ToArray(), SkipReason = "Protected or linked child folder left in place." });
                else
                {
                    foreach (string entry in item.Entries)
                    {
                        OperationPause.Wait(token);
                        token.ThrowIfCancellationRequested();
                        plan.Add(new() { Items = [WorkflowMoves.Move(entry, Path.Combine(item.Root, Path.GetFileName(entry)), mode, timing)] });
                    }
                    plan.Add(new() { Items = [new(item.Child, null, "empty", true)] });
                }
            return WorkflowMoves.RunStandaloneOrRecipe(recovery, roots, scope == FolderFlattenScope.OneLayer ? OperationId.FlattenOneLayer : OperationId.FlattenAllLayers,
                plan, mode, saveResumableRun, progress, token, timing);
        }
    }

    public Task<ConversionResult> ApplyPlanAsync(FlattenPlan plan, IReadOnlySet<string> selectedGroups,
        IProgress<ConversionProgress>? progress = null, CancellationToken token = default,
        RecoveryVerificationMode verification = OperationCapabilities.DefaultFileMoveRecoveryVerification,
        bool saveResumableRun = true, FileCheckTiming timing = OperationCapabilities.DefaultFileMoveCheckTiming) =>
        Task.Run(() => ApplyPlan(plan, selectedGroups, progress, token, verification, saveResumableRun, timing), token);

    private ConversionResult ApplyPlan(FlattenPlan plan, IReadOnlySet<string> selectedGroups,
        IProgress<ConversionProgress>? progress, CancellationToken token, RecoveryVerificationMode verification,
        bool saveResumableRun, FileCheckTiming timing)
    {
        if (!Enum.IsDefined(verification)) throw new ArgumentOutOfRangeException(nameof(verification));
        timing = WorkflowMoves.TimingForStandalone(timing);
        var approved = plan.Moves.Where(move => selectedGroups.Contains(move.Group)).ToArray();
        var cleanup = plan.Removals(approved);
        if (approved.Length == 0 && cleanup.Count == 0)
            throw new InvalidOperationException("Select at least one move or preview a folder with empty subfolders.");
        var affectedRoots = plan.Roots.Where(root => approved.Any(move => Paths.Equals(root, move.Root)) ||
            cleanup.Any(path => WorkflowSession.IsWithin(root, path))).ToArray();
        CheckRecovery(affectedRoots, token);
        var workspaceRoot = affectedRoots.FirstOrDefault(WorkflowMoves.IsAvailableFolder);
        if (workspaceRoot == null)
        {
            var skipped = approved.Select(move => Skipped(move.Source, "The selected folder is unavailable."))
                .Concat(cleanup.Select(path => Skipped(path, "The selected folder is unavailable."))).Concat(plan.Issues).ToArray();
            return new(skipped, false) { Found = skipped.Length };
        }
        var roots = affectedRoots.Where(root => !Paths.Equals(root, workspaceRoot)).Prepend(workspaceRoot).ToArray();
        progress?.Report(new(0, 0, approved.Length + cleanup.Count, 0, "Preparing recovery for file moves…", "00:00:00") { IsIndeterminate = true });
        var moves = approved.GroupBy(move => move.Group, Paths).Select(group =>
        {
            OperationPause.Wait(token);
            token.ThrowIfCancellationRequested();
            return WorkflowMoves.ApprovedGroup(group.Select(move => new WorkflowMove(move.Source, move.Destination, "", move.IsDirectory)), verification, timing);
        }).ToList();
        moves.AddRange(cleanup.Select(path => new WorkflowMoveGroup { Items = [new(path, null, "empty", true)] }));
        var result = WorkflowMoves.RunStandaloneOrRecipe(recovery, roots,
            plan.Levels == 1 ? OperationId.FlattenOneLayer : OperationId.FlattenAllLayers,
            moves, verification, saveResumableRun, progress, token, timing, skipUnavailableMoveGroups: true);
        return result with { Files = result.Files.Concat(plan.Issues).ToArray(), Found = result.Found + plan.Issues.Count };
    }
}
