using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.FileOperations;

public sealed record FlattenPreviewMove(string Root, string Source, string Destination, bool IsDirectory, string Group);

internal sealed record FlattenCleanup(string Root, string Folder, string[] Entries);

/// <summary>Final destination paths and conditional empty-folder cleanup for a single depth.</summary>
public sealed class FlattenPreviewPlan
{
    internal FlattenPreviewPlan(string[] roots, int? levels, List<FlattenPreviewMove> moves,
        List<ConversionFileResult> issues, List<FlattenCleanup> cleanup)
    {
        Roots = roots;
        Levels = levels;
        Moves = moves.AsReadOnly();
        Issues = issues.AsReadOnly();
        this.cleanup = cleanup;
    }

    internal string[] Roots { get; }
    internal int? Levels { get; }
    private readonly List<FlattenCleanup> cleanup;
    public IReadOnlyList<FlattenPreviewMove> Moves { get; }
    public IReadOnlyList<ConversionFileResult> Issues { get; }

    public IReadOnlyList<string> FoldersToRemove(IReadOnlySet<string> selectedGroups) =>
        Removals(Moves.Where(move => selectedGroups.Contains(move.Group)).ToArray());

    internal IReadOnlyList<string> Removals(IReadOnlyList<FlattenPreviewMove> approved)
    {
        if (approved.Count == 0 && Moves.Count != 0) return [];
        var settled = approved.Select(move => move.Source).ToHashSet(InputSelection.Paths);
        var affected = approved.Select(move => Path.GetDirectoryName(move.Source)!).ToHashSet(InputSelection.Paths);
        var partiallySelected = Moves.Where(move => !settled.Contains(move.Source))
            .Select(move => move.Root).ToHashSet(InputSelection.Paths);
        var removals = new List<string>();
        foreach (var candidate in cleanup)
        {
            if (partiallySelected.Contains(candidate.Root) && !affected.Contains(candidate.Folder) ||
                !candidate.Entries.All(settled.Contains)) continue;
            removals.Add(candidate.Folder);
            settled.Add(candidate.Folder);
            affected.Add(Path.GetDirectoryName(candidate.Folder)!);
        }
        return removals;
    }
}

public sealed partial class FlattenFolderLayer
{
    /// <summary>Plans a fixed positive depth, or all levels when the depth is null.</summary>
    public Task<FlattenPreviewPlan> PreviewPlanAsync(IEnumerable<string> folders, int? levels, CancellationToken token = default) =>
        Task.Run(() => PlanPreview(folders, levels, token), token);

    public Task<ConversionResult> ApplyPreviewAsync(FlattenPreviewPlan plan, IReadOnlySet<string> selectedGroups,
        IProgress<ConversionProgress>? progress = null, CancellationToken token = default,
        RecoveryVerificationMode verification = OperationCapabilities.DefaultFileMoveRecoveryVerification,
        bool saveResumableRun = true, FileCheckTiming timing = OperationCapabilities.DefaultFileMoveCheckTiming) =>
        Task.Run(() => ApplyPreview(plan, selectedGroups, progress, token, verification, saveResumableRun, timing), token);

    private static FlattenPreviewPlan PlanPreview(IEnumerable<string> folders, int? levels, CancellationToken token)
    {
        if (levels is <= 0) throw new ArgumentOutOfRangeException(nameof(levels), "Enter a positive number of levels.");
        var roots = SelectedRoots(folders);
        var ready = new List<FlattenPreviewMove>();
        var issues = new List<ConversionFileResult>();
        var cleanup = new List<FlattenCleanup>();
        foreach (string root in roots)
        {
            token.ThrowIfCancellationRequested();
            var existing = new DirectoryInfo(root).EnumerateFileSystemInfos().ToArray();
            var occupied = existing.Select(entry => entry.FullName).ToHashSet(Paths);
            var existingStems = existing.OfType<FileInfo>().Where(entry => FilenameRenameService.IsPairMember(entry.Name))
                .Select(entry => Path.GetFileNameWithoutExtension(entry.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var pending = new Stack<(FileSystemInfo Folder, int Depth)>(
                existing.OfType<DirectoryInfo>().OrderByDescending(entry => entry.FullName, Paths).Select(entry => ((FileSystemInfo)entry, 1)));
            var candidates = new List<FlattenPreviewMove>();
            var protectedPairs = new HashSet<string>(Paths);
            var foldersInRoot = new List<FlattenCleanup>();

            while (pending.TryPop(out var next))
            {
                token.ThrowIfCancellationRequested();
                string folder = next.Folder.FullName;
                if (Protected(next.Folder))
                {
                    issues.Add(Skipped(folder, "Protected or linked folder left in place."));
                    continue;
                }
                FileSystemInfo[] entries;
                try
                {
                    RunSession.CheckPlainPath(folder);
                    entries = new DirectoryInfo(folder).EnumerateFileSystemInfos().OrderBy(entry => entry.FullName, Paths).ToArray();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    issues.Add(Skipped(folder, "Could not read folder. " + error.Message));
                    continue;
                }
                foldersInRoot.Add(new(root, folder, entries.Select(entry => entry.FullName).ToArray()));
                foreach (var entry in entries.Reverse())
                {
                    token.ThrowIfCancellationRequested();
                    bool directory = entry is DirectoryInfo;
                    if (directory && (levels == null || next.Depth < levels.Value))
                        pending.Push((entry, next.Depth + 1));
                    else if (Protected(entry))
                    {
                        issues.Add(Skipped(entry.FullName, "Protected or linked item left in place."));
                        if (!directory && FilenameRenameService.IsPairMember(entry.FullName))
                            protectedPairs.Add(FilenameRenameService.ApprovalGroup(entry.FullName));
                    }
                    else
                        candidates.Add(new(root, entry.FullName, Path.Combine(root, entry.Name), directory,
                            directory ? "folder:" + entry.FullName : FilenameRenameService.ApprovalGroup(entry.FullName)));
                }
            }
            // Descendant folders must be considered before their containing folders.
            foldersInRoot.Reverse();
            cleanup.AddRange(foldersInRoot);
            var duplicatePaths = candidates.CountBy(move => move.Destination, Paths).Where(pair => pair.Value > 1)
                .Select(pair => pair.Key).ToHashSet(Paths);
            var duplicateStems = candidates.Where(IsPairMember).GroupBy(move => Path.GetFileNameWithoutExtension(move.Destination), StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Select(move => move.Group).Distinct(Paths).Skip(1).Any())
                .Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var group in candidates.OrderBy(move => move.Source, Paths).GroupBy(move => move.Group, Paths))
            {
                token.ThrowIfCancellationRequested();
                string? issue = protectedPairs.Contains(group.Key) ? "A companion file is protected or linked."
                    : group.Any(move => occupied.Contains(move.Destination) ||
                    IsPairMember(move) && existingStems.Contains(Path.GetFileNameWithoutExtension(move.Destination)))
                    ? "The destination or one of its companion names is already in use."
                    : group.Any(move => duplicatePaths.Contains(move.Destination) ||
                        IsPairMember(move) && duplicateStems.Contains(Path.GetFileNameWithoutExtension(move.Destination)))
                        ? "Multiple inputs would use the same destination name or companion names." : null;
                if (issue == null) ready.AddRange(group);
                else issues.AddRange(group.Select(move => Skipped(move.Source, issue, move.Destination)));
            }
        }
        return new(roots, levels, ready, issues, cleanup);
    }

    private ConversionResult ApplyPreview(FlattenPreviewPlan plan, IReadOnlySet<string> selectedGroups,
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
            token.ThrowIfCancellationRequested();
            return WorkflowMoves.ApprovedGroup(group.Select(move => new WorkflowMove(move.Source, move.Destination, "", move.IsDirectory)), verification, timing);
        }).ToList();
        moves.AddRange(cleanup.Select(path => new WorkflowMoveGroup { Items = [new(path, null, "empty", true)] }));
        var result = WorkflowMoves.RunStandaloneOrRecipe(recovery, roots,
            plan.Levels == 1 ? OperationId.FlattenOneLayer : OperationId.FlattenAllLayers,
            moves, verification, saveResumableRun, progress, token, timing, skipUnavailableMoveGroups: true);
        return result with { Files = result.Files.Concat(plan.Issues).ToArray(), Found = result.Found + plan.Issues.Count };
    }

    private static bool Protected(FileSystemInfo entry) =>
        InputSelection.IsExcludedFolder(entry.Name) || entry.Name.Equals(".karaoke-run-lease", StringComparison.OrdinalIgnoreCase) ||
        (entry.Attributes & FileAttributes.ReparsePoint) != 0;

    private static bool IsPairMember(FlattenPreviewMove move) => !move.IsDirectory && FilenameRenameService.IsPairMember(move.Source);

    private static ConversionFileResult Skipped(string source, string reason, string? target = null) =>
        new(source, ConversionStatus.Skipped, target == null ? [] : [target], reason);
}
