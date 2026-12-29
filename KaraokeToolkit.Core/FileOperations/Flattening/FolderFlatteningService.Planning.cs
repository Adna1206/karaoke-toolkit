using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.FileOperations.Flattening;

public sealed partial class FolderFlatteningService
{
    /// <summary>Plans a fixed positive depth, or all levels when the depth is null.</summary>
    public Task<FlattenPlan> PlanAsync(IEnumerable<string> folders, int? levels, CancellationToken token = default, Action<string, int>? onFolder = null) =>
        Task.Run(() => BuildPlan(folders, levels, token, onFolder), token);

    private static FlattenPlan BuildPlan(IEnumerable<string> folders, int? levels, CancellationToken token, Action<string, int>? onFolder)
    {
        if (levels is <= 0) throw new ArgumentOutOfRangeException(nameof(levels), "Enter a positive number of levels.");
        var roots = SelectedRoots(folders);
        var ready = new List<FlattenPlanMove>();
        var issues = new List<ConversionFileResult>();
        var cleanup = new List<FlattenCleanup>();
        foreach (string root in roots)
        {
            token.ThrowIfCancellationRequested();
            var existing = new DirectoryInfo(root).EnumerateFileSystemInfos().ToArray();
            var occupied = existing.Select(entry => entry.FullName).ToHashSet(Paths);
            var existingStems = existing.OfType<FileInfo>().Where(entry => KaraokeCompanions.IsMember(entry.Name))
                .Select(entry => Path.GetFileNameWithoutExtension(entry.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var pending = new Stack<(FileSystemInfo Folder, int Depth)>(
                existing.OfType<DirectoryInfo>().OrderByDescending(entry => entry.FullName, Paths).Select(entry => ((FileSystemInfo)entry, 1)));
            var candidates = new List<FlattenPlanMove>();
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
                onFolder?.Invoke(folder, entries.Length);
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
                        if (!directory && KaraokeCompanions.IsMember(entry.FullName))
                            protectedPairs.Add(KaraokeCompanions.ApprovalGroup(entry.FullName));
                    }
                    else
                        candidates.Add(new(root, entry.FullName, Path.Combine(root, entry.Name), directory,
                            directory ? "folder:" + entry.FullName : KaraokeCompanions.ApprovalGroup(entry.FullName)));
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

    public Task<ConversionResult> PlanAsync(IEnumerable<string> folders, FolderFlattenScope scope, CancellationToken token = default) =>
        Task.Run(() => DescribePlan(CollectScope(folders, scope, token).Folders), token);

    private (string[] Roots, List<(string Root, string Child, string[] Entries, bool Protected)> Folders) CollectScope(
        IEnumerable<string> folders, FolderFlattenScope scope, CancellationToken token)
    {
        if (!Enum.IsDefined(scope)) throw new ArgumentOutOfRangeException(nameof(scope));

        var roots = SelectedRoots(folders);
        CheckRecovery(roots, token);

        var work = new List<(string Root, string Child, string[] Entries, bool Protected)>();
        foreach (string root in roots)
            foreach (string child in Directory.GetDirectories(root).Order(Paths))
                ReadFolder(root, child);
        return (roots, work);

        void ReadFolder(string root, string child)
        {
            token.ThrowIfCancellationRequested();
            bool linked = IsLinked(child);
            bool isProtected = linked || InputSelection.IsExcludedFolder(Path.GetFileName(child));
            if (scope == FolderFlattenScope.AllLayers)
            {
                if (isProtected)
                {
                    work.Add((root, child, [], true));
                    return; // Never enumerate a protected subtree or follow a directory link.
                }
                RunSession.CheckPlainPath(child);
                foreach (string descendant in Directory.GetDirectories(child).Order(Paths))
                    ReadFolder(root, descendant);
                // Children precede parents so empty directories can be removed from the bottom up.
                work.Add((root, child, Directory.GetFiles(child).Order(Paths).ToArray(), false));
            }
            else
                work.Add((root, child, linked ? [] : Directory.GetFileSystemEntries(child).Order(Paths).ToArray(), isProtected));
        }

    }

    private static ConversionResult DescribePlan(List<(string Root, string Child, string[] Entries, bool Protected)> work)
    {
        var planned = work.SelectMany(w => w.Protected
            ? new[] { new ConversionFileResult(w.Child, ConversionStatus.Skipped, [], "Protected or linked child folder left in place.") }
            : w.Entries.Select(source => new ConversionFileResult(source, ConversionStatus.Succeeded,
                [Path.Combine(w.Root, Path.GetFileName(source))], "Planned move"))
                .Append(new(w.Child, ConversionStatus.Succeeded, [], "Remove folder only if empty after planned moves."))).ToArray();
        var duplicates = planned.Where(p => p.Outputs.Count > 0).GroupBy(p => p.Outputs[0], Paths).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(Paths);
        return new(planned.Select(p => p.Outputs.Count > 0 && (File.Exists(p.Outputs[0]) || Directory.Exists(p.Outputs[0]) || duplicates.Contains(p.Outputs[0]))
            ? p with { Status = ConversionStatus.Failed, Message = "Destination collision; move will be blocked." } : p).ToArray(), false) { Found = planned.Length };
    }

    private static bool Protected(FileSystemInfo entry) =>
        InputSelection.IsExcludedFolder(entry.Name) || entry.Name.Equals(".karaoke-run-lease", StringComparison.OrdinalIgnoreCase) ||
        (entry.Attributes & FileAttributes.ReparsePoint) != 0;

    private static bool IsPairMember(FlattenPlanMove move) => !move.IsDirectory && KaraokeCompanions.IsMember(move.Source);

    private static ConversionFileResult Skipped(string source, string reason, string? target = null) =>
        new(source, ConversionStatus.Skipped, target == null ? [] : [target], reason);

    private static bool IsLinked(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static string[] SelectedRoots(IEnumerable<string> folders)
    {
        string[] selected = folders.Select(path => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(path))).Distinct(Paths).ToArray();
        if (selected.Length == 0) throw new ArgumentException("Select at least one folder.");
        foreach (string folder in selected)
        {
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("Selected folder is missing: " + folder);
            if (Paths.Equals(folder, Path.TrimEndingDirectorySeparator(Path.GetPathRoot(folder)!)))
                throw new ArgumentException("Select a folder inside a drive or volume, not the volume root: " + folder);
            RunSession.CheckPlainPath(folder);
            if (folder.Split(Path.DirectorySeparatorChar).Any(InputSelection.IsExcludedFolder))
                throw new IOException("Recovery and Damaged folders cannot be flattened: " + folder);
        }
        // Nested selections are covered by their selected ancestor.
        return selected.Where(folder => !selected.Any(parent => !Paths.Equals(parent, folder) &&
            WorkflowSession.IsWithin(parent, folder))).Order(Paths).ToArray();
    }

    private void CheckRecovery(IEnumerable<string> roots, CancellationToken token)
    {
        foreach (string root in roots)
        {
            token.ThrowIfCancellationRequested();
            if (recovery.Find(root, true).Count > 0)
                throw new IOException("Recover interrupted work before flattening: " + root);
        }
    }
}
