using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.FileOperations.AlphabeticalGrouping;

public enum AlphabeticalOrganizeScope { Files, Folders }

/// <summary>Moves files recursively or immediate child folders into A–Z/# folders.</summary>
public sealed partial class AlphabeticalOrganizer(RecoveryStore? recovery = null)
{
    private static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly RecoveryStore recovery = recovery ?? new();

    public Task<ConversionResult> RunAsync(IEnumerable<string> inputs, AlphabeticalOrganizeScope scope,
        IProgress<ConversionProgress>? progress = null, CancellationToken token = default, bool ignoreLeadingThe = false,
        RecoveryVerificationMode verificationMode = OperationCapabilities.DefaultFileMoveRecoveryVerification, bool saveResumableRun = true,
        FileCheckTiming timing = OperationCapabilities.DefaultFileMoveCheckTiming, string? trackIdSeparator = null)
        => Task.Run(() => Run(inputs, scope, progress, token, ignoreLeadingThe, verificationMode: verificationMode,
            saveResumableRun: saveResumableRun, timing: timing, trackIdSeparator: trackIdSeparator), token);

    public Task<ConversionResult> ApplyPlanAsync(IEnumerable<string> inputs, AlphabeticalOrganizeScope scope,
        AlphabeticalGroupingPlan approved, IProgress<ConversionProgress>? progress = null, CancellationToken token = default,
        bool ignoreLeadingThe = false, RecoveryVerificationMode verificationMode = OperationCapabilities.DefaultFileMoveRecoveryVerification,
        bool saveResumableRun = true, FileCheckTiming timing = OperationCapabilities.DefaultFileMoveCheckTiming,
        string? trackIdSeparator = null)
        => Task.Run(() => ApplyApproved(inputs, scope, approved, progress, token, ignoreLeadingThe, verificationMode,
            saveResumableRun, timing, trackIdSeparator), token);

    private ConversionResult ApplyApproved(IEnumerable<string> inputs, AlphabeticalOrganizeScope scope, AlphabeticalGroupingPlan approved,
        IProgress<ConversionProgress>? progress, CancellationToken token, bool ignoreLeadingThe,
        RecoveryVerificationMode mode, bool saveResumableRun, FileCheckTiming timing, string? trackIdSeparator)
    {
        if (!Enum.IsDefined(scope)) throw new ArgumentOutOfRangeException(nameof(scope));
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        timing = WorkflowMoves.TimingForStandalone(timing);
        bool files = scope == AlphabeticalOrganizeScope.Files;
        if (!files) trackIdSeparator = null;
        ValidateTrackIdSeparator(trackIdSeparator);
        var selected = inputs.Select(path => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(path))).ToArray();
        var sources = new HashSet<string>(Paths);
        foreach (var row in approved.Items)
        {
            OperationPause.Wait(token);
            token.ThrowIfCancellationRequested();
            string? parent = Path.GetDirectoryName(row.Source);
            if (!WorkflowMoves.IsNormalizedPath(row.Source) || parent == null || !sources.Add(row.Source) ||
                !(files ? WorkflowMoves.IsApprovedSource(selected, row.Source, includeCompanions: true) : selected.Contains(parent, Paths)) ||
                !Paths.Equals(row.Destination, Destination(parent, row.Source, files && ignoreLeadingThe, trackIdSeparator)))
                throw new ArgumentException("The approved alphabetical grouping plan contains an invalid source or destination.");
        }
        var ready = approved.Items.Where(row => row.CanApply).ToArray();
        WorkflowMoves.CheckApprovedRecovery(recovery, ready.SelectMany(row =>
            new[] { Path.GetDirectoryName(row.Source)!, Path.GetDirectoryName(row.Destination)! }), token);
        progress?.Report(new(0, 0, approved.Items.Count, 0, "Preparing recovery for file moves…", "00:00:00") { IsIndeterminate = true });
        var groups = approved.Items.GroupBy(row => ApprovalGroup(row.Source, scope), Paths)
            .Select(group =>
            {
                OperationPause.Wait(token);
                token.ThrowIfCancellationRequested();
                return group.FirstOrDefault(row => !row.CanApply) is { } issue
                    ? new WorkflowMoveGroup { Items = group.Select(row => new WorkflowMove(row.Source, null, "")).ToArray(), SkipReason = issue.Issue }
                    : WorkflowMoves.ApprovedGroup(group.Select(row => new WorkflowMove(row.Source, row.Destination, "", !files)), mode, timing);
            }).ToList();
        return WorkflowMoves.RunApproved(recovery, files ? OperationId.OrganizeFiles : OperationId.OrganizeFolders, groups, mode,
            saveResumableRun, progress, token, timing);
    }

    private ConversionResult Run(IEnumerable<string> inputs, AlphabeticalOrganizeScope scope, IProgress<ConversionProgress>? progress,
        CancellationToken token, bool ignoreLeadingThe,
        RecoveryVerificationMode verificationMode = OperationCapabilities.DefaultFileMoveRecoveryVerification,
        bool saveResumableRun = true, FileCheckTiming timing = OperationCapabilities.DefaultFileMoveCheckTiming,
        string? trackIdSeparator = null)
    {
        if (!Enum.IsDefined(scope)) throw new ArgumentOutOfRangeException(nameof(scope));

        var work = Collect(inputs, scope, token, checkAllRecoveryRoots: false, folder => ReadEntries(folder, token), out var moveRoots);
        bool files = scope == AlphabeticalOrganizeScope.Files;
        var groups = Groups(work, files && ignoreLeadingThe, files ? trackIdSeparator : null, token);
        if (token.IsCancellationRequested) return new([], true);
        progress?.Report(new(0, 0, 0, 0, "Preparing recovery for file moves…", "00:00:00") { IsIndeterminate = true });
        var mode = WorkflowSession.Current.Value?.Data.VerificationMode ?? verificationMode;
        timing = WorkflowMoves.TimingForStandalone(timing);
        var plan = groups.Select(group =>
        {
            OperationPause.Wait(token);
            token.ThrowIfCancellationRequested();
            return new WorkflowMoveGroup { Items = group.Select(move => WorkflowMoves.Move(move.Source, move.Target, mode, timing)).ToArray() };
        }).ToList();
        return WorkflowMoves.RunStandaloneOrRecipe(recovery, moveRoots,
            scope == AlphabeticalOrganizeScope.Files ? OperationId.OrganizeFiles : OperationId.OrganizeFolders,
            plan, mode, saveResumableRun, progress, token, timing);
    }
}
