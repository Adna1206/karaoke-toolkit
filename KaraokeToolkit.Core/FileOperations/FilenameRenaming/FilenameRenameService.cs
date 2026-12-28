using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.FileOperations.FilenameRenaming;

/// <summary>Plans same-folder filename changes and publishes the approved names through move recovery.</summary>
public sealed partial class FilenameRenameService(RecoveryStore? recovery = null)
{
    private readonly RecoveryStore recovery = recovery ?? new();
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    public static IReadOnlyList<string> Extensions { get; } = Array.AsReadOnly(InputSelection.Extensions.ToArray());

    public Task<ConversionResult> ApplyAsync(FilenameRenameRequest request, FilenameRenamePlan approved,
        RecoveryVerificationMode verification, bool saveResumableRun,
        IProgress<ConversionProgress>? progress = null, CancellationToken token = default,
        FileCheckTiming timing = OperationCapabilities.DefaultFileMoveCheckTiming,
        RecoveryVerificationMode writeVerification = OperationCapabilities.DefaultFileWriteRecoveryVerification,
        ConversionOptions? options = null) =>
        Task.Run(() => Apply(request, approved, verification, saveResumableRun, progress, token, timing,
            writeVerification, options ?? new()), token);

    private ConversionResult Apply(FilenameRenameRequest request, FilenameRenamePlan approved,
        RecoveryVerificationMode verification, bool saveResumableRun, IProgress<ConversionProgress>? progress,
        CancellationToken token, FileCheckTiming timing, RecoveryVerificationMode writeVerification, ConversionOptions options)
    {
        if (!Enum.IsDefined(verification) || !Enum.IsDefined(writeVerification)) throw new ArgumentException("Unknown recovery verification mode.");
        if (request.RenameZipMembers && (!Enum.IsDefined(options.ZipAlgorithm) || !Enum.IsDefined(options.ZipCompression)))
            throw new ArgumentException("Unknown ZIP compression setting.");
        timing = WorkflowMoves.TimingForStandalone(timing);
        if (!approved.CanApply) throw new InvalidOperationException("There are no applicable renames.");

        var selected = request.Inputs.Select(path => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(path))).ToArray();
        var ready = approved.Items.Where(item => item.Destination != null).ToArray();
        var sources = new HashSet<string>(InputSelection.Paths);
        var targets = new HashSet<string>(Names);
        if (ready.Any(item => !WorkflowMoves.IsNormalizedPath(item.Source) || !WorkflowMoves.IsNormalizedPath(item.Destination!) ||
            !WorkflowMoves.IsApprovedSource(selected, item.Source, includeCompanions: true) ||
            !InputSelection.Paths.Equals(Path.GetDirectoryName(item.Source), Path.GetDirectoryName(item.Destination)) ||
            !InputSelection.Paths.Equals(Path.GetDirectoryName(item.Source), Path.GetDirectoryName(item.Group)) ||
            StringComparer.Ordinal.Equals(item.Source, item.Destination) ||
            !Names.Equals(Path.GetExtension(item.Source), Path.GetExtension(item.Destination)) ||
            (request.RenameZipMembers && IsZip(item.Source)) != (item.ZipSourceMetadata != null) ||
            item.ZipSourceMetadata != null && (!InputSelection.Paths.Equals(item.Source, item.Group) ||
                !ZipFilenameRename.IsValid(item.ZipMembers.ToArray(), item.Destination!)) ||
            !sources.Add(item.Source) || !targets.Add(item.Destination!)))
            throw new ArgumentException("The approved rename plan contains an invalid source or destination.");
        WorkflowMoves.CheckApprovedRecovery(recovery, ready.Select(item => Path.GetDirectoryName(item.Source)!), token);

        progress?.Report(new(0, 0, approved.Items.Count, 0, "Preparing recovery for renames…", "00:00:00") { IsIndeterminate = true });
        var issues = approved.Items.Where(item => item.Destination == null)
            .Select(item => new ConversionFileResult(item.Source, ConversionStatus.Skipped, [], item.Issue ?? "No change."));
        var unchanged = approved.Items.Where(item => item.IsUnchanged && item.Destination == null)
            .ToLookup(item => item.Group, item => item.Source, InputSelection.Paths);
        var moves = ready.GroupBy(item => item.Group, InputSelection.Paths).Select(group =>
        {
            OperationPause.Wait(token);
            token.ThrowIfCancellationRequested();
            var mode = group.First().ZipSourceMetadata == null ? verification : writeVerification;
            var moveGroup = WorkflowMoves.ApprovedGroup(group.Select(item => new WorkflowMove(item.Source, item.Destination, "")), mode, timing);
            if (request.Cleanup != null && unchanged.Contains(group.Key))
                moveGroup.UnchangedCompanions = unchanged[group.Key].ToArray();
            if (group.First() is { ZipSourceMetadata: { } metadata } zip)
            {
                if (moveGroup.Items.Length != 1) throw new ArgumentException("A ZIP rename requires its own group.");
                moveGroup.ZipRewrite = new(Guid.NewGuid(), zip.ZipMembers.ToArray(), metadata, writeVerification, options.ZipAlgorithm, options.ZipCompression);
            }
            return moveGroup;
        }).ToList();

        var operation = request.Cleanup != null ? OperationId.CleanUpFilenames :
            request.TrackIdSeparator.HasValue ? OperationId.ChangeTrackIdSeparator : OperationId.RenameByPattern;
        var result = WorkflowMoves.RunApproved(recovery, operation, moves,
            verification, saveResumableRun, progress, token, timing);
        return result with { Files = result.Files.Concat(issues).ToArray(), Found = approved.Items.Count };
    }

    internal static bool IsZip(string path) => Names.Equals(Path.GetExtension(path), ".zip");

}
