using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.FileOperations.DiscGrouping;

/// <summary>Applies the approved Disc ID layout using the standalone move checkpoint.</summary>
public sealed partial class DiscGroupingService(RecoveryStore? recovery = null)
{
    private readonly RecoveryStore recovery = recovery ?? new();

    public Task<ConversionResult> ApplyAsync(DiscGroupingRequest request, DiscGroupingPlan plan,
        RecoveryVerificationMode moveVerification, RecoveryVerificationMode writeVerification,
        bool saveResumableRun, FileCheckTiming timing, ConversionOptions options,
        IProgress<ConversionProgress>? progress = null, CancellationToken token = default) =>
        Task.Run(() => Apply(request, plan, moveVerification, writeVerification, saveResumableRun, timing,
            options, progress, token), token);

    private ConversionResult Apply(DiscGroupingRequest request, DiscGroupingPlan plan,
        RecoveryVerificationMode moveVerification, RecoveryVerificationMode writeVerification,
        bool saveResumableRun, FileCheckTiming timing, ConversionOptions options,
        IProgress<ConversionProgress>? progress, CancellationToken token)
    {
        if (!Enum.IsDefined(moveVerification) || !Enum.IsDefined(writeVerification))
            throw new ArgumentException("Unknown recovery verification mode.");
        if (request.RewriteZipMembers && (!Enum.IsDefined(options.ZipAlgorithm) || !Enum.IsDefined(options.ZipCompression)))
            throw new ArgumentException("Unknown ZIP compression setting.");
        timing = WorkflowMoves.TimingForStandalone(timing);
        var inputs = request.Inputs.Select(path => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(path))).ToArray();
        var ready = plan.Items.Where(item => item.Destination != null).ToArray();
        if (ready.Length == 0) throw new InvalidOperationException("There are no approved Disc ID moves.");
        var sources = new HashSet<string>(InputSelection.Paths);
        var targets = new HashSet<string>(Names);
        if (ready.Any(item => !IsDestination(item.Source, item.Destination!) ||
            !WorkflowMoves.IsApprovedSource(inputs, item.Source, includeCompanions: true) ||
            StringComparer.Ordinal.Equals(item.Source, item.Destination) && item.ZipSourceMetadata == null ||
            (request.RewriteZipMembers && FilenameRenameService.IsZip(item.Source)) != (item.ZipSourceMetadata != null) ||
            item.ZipSourceMetadata != null && !ZipFilenameRename.IsValid(item.ZipMembers.ToArray(), item.Destination!) ||
            !sources.Add(item.Source) || !targets.Add(item.Destination!)))
            throw new ArgumentException("The approved Disc ID plan contains an invalid source or destination.");

        WorkflowMoves.CheckApprovedRecovery(recovery, ready.SelectMany(item => new[]
            { Path.GetDirectoryName(item.Source)!, Path.GetDirectoryName(item.Destination!)! }), token);
        progress?.Report(new(0, 0, plan.Items.Count, 0, "Preparing recovery for Disc ID groups…", "00:00:00") { IsIndeterminate = true });
        var moves = new List<WorkflowMoveGroup>();
        foreach (var group in ready.GroupBy(item => KaraokeCompanions.ApprovalGroup(item.Source), InputSelection.Paths))
        {
            OperationPause.Wait(token);
            token.ThrowIfCancellationRequested();
            var first = group.First();
            if (group.Any(item => !Names.Equals(KaraokeCompanions.ApprovalGroup(item.Destination!),
                KaraokeCompanions.ApprovalGroup(first.Destination!))))
                throw new ArgumentException("A disc group contains inconsistent companion destinations.");
            var mode = first.ZipSourceMetadata != null ? writeVerification : moveVerification;
            var movesForGroup = WorkflowMoves.ApprovedGroup(group.Select(item => new WorkflowMove(item.Source, item.Destination, "")), mode, timing);
            if (first.ZipSourceMetadata is { } metadata)
                movesForGroup.ZipRewrite = new(Guid.NewGuid(), first.ZipMembers.ToArray(), metadata, writeVerification,
                    options.ZipAlgorithm, options.ZipCompression);
            moves.Add(movesForGroup);
        }

        var result = WorkflowMoves.RunApproved(recovery, OperationId.GroupByDiscId, moves,
            moveVerification, saveResumableRun, progress, token, timing);
        var skipped = plan.Items.Where(item => item.Destination == null)
            .Select(item => new ConversionFileResult(item.Source, ConversionStatus.Skipped, [], item.Issue ?? "No change."));
        return result with { Files = result.Files.Concat(skipped).ToArray(), Found = plan.Items.Count };
    }

    internal static bool IsDestination(string source, string destination)
    {
        if (!WorkflowMoves.IsNormalizedPath(source) || !WorkflowMoves.IsNormalizedPath(destination) ||
            !Names.Equals(Path.GetExtension(source), Path.GetExtension(destination))) return false;
        string? sourceFolder = Path.GetDirectoryName(source);
        string? targetFolder = Path.GetDirectoryName(destination);
        return sourceFolder != null && targetFolder != null && (InputSelection.Paths.Equals(sourceFolder, targetFolder) ||
            InputSelection.Paths.Equals(sourceFolder, Path.GetDirectoryName(targetFolder)));
    }
}
