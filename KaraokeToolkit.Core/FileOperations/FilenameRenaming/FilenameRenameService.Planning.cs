using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Naming;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.FileOperations.FilenameRenaming;

public sealed partial class FilenameRenameService
{
    public Task<FilenameRenamePlan> PlanAsync(FilenameRenameRequest request, CancellationToken token = default) =>
        Task.Run(() => Plan(request, token), token);

    public sealed class InputSnapshot
    {
        internal InputSnapshot(IReadOnlyList<FolderScan> shallow, IReadOnlyList<FolderScan>? recursive, string? recursiveError)
        {
            Shallow = shallow;
            Recursive = recursive;
            RecursiveError = recursiveError;
        }

        internal IReadOnlyList<FolderScan> Shallow { get; }
        internal IReadOnlyList<FolderScan>? Recursive { get; }
        internal string? RecursiveError { get; }

        internal IReadOnlyList<FolderScan> Folders(bool recurse) =>
            recurse ? Recursive ?? throw new IOException(RecursiveError) : Shallow;
    }
    internal sealed record FolderScan(string Path, Dictionary<string, int> Existing, HashSet<string> PairedStems, RenameGroup[] Groups,
        string[] Children);
    internal sealed record RenameGroup(string[] Sources, string? Error);

    public static InputSnapshot ReadInputs(IReadOnlyList<string> inputs, CancellationToken token, Action<string, int>? onFolder = null)
    {
        var listings = new Dictionary<string, FolderScan>(InputSelection.Paths);
        var shallow = Scan(inputs, false, ReadFolder, token);
        try
        {
            return new(shallow, Scan(inputs, true, ReadFolder, token), null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new(shallow, null, error.Message);
        }

        FolderScan ReadFolder(string folder)
        {
            if (!listings.TryGetValue(folder, out var entries))
            {
                listings[folder] = entries = ReadDirectory(folder, token);
                onFolder?.Invoke(folder, entries.Existing.Count);
            }
            return entries;
        }
    }

    public static FilenameRenamePlan Plan(FilenameRenameRequest request, InputSnapshot snapshot, CancellationToken token,
        Action<FilenameRenameItem>? onPlanned = null) =>
        Plan(request, token, snapshot.Folders(request.Recurse), onPlanned);

    internal static InputSnapshot ReadInputs(IReadOnlyList<string> inputs, bool recurse, CancellationToken token)
    {
        var folders = Scan(inputs, recurse, folder => ReadDirectory(folder, token), token);
        return recurse ? new([], folders, null) : new(folders, null, null);
    }

    private static IReadOnlyList<FolderScan> Scan(IReadOnlyList<string> inputs, bool recurse,
        Func<string, FolderScan> readFolder, CancellationToken token)
    {
        var folders = new Dictionary<string, HashSet<string>?>(InputSelection.Paths);
        foreach (string input in InputSelection.Normalize(inputs))
        {
            token.ThrowIfCancellationRequested();
            if (Directory.Exists(input))
            {
                var pending = new Stack<string>();
                pending.Push(input);
                while (pending.TryPop(out string? folder))
                {
                    token.ThrowIfCancellationRequested();
                    folders[folder] = null;
                    if (recurse)
                        foreach (string child in readFolder(folder).Children)
                            pending.Push(child);
                }
            }
            else
            {
                if (!IsSupported(input)) throw new ArgumentException("Unsupported rename input: " + input);
                string parent = Path.GetDirectoryName(input)!;
                if (!folders.TryGetValue(parent, out var selected))
                    folders[parent] = selected = new(InputSelection.Paths);
                selected?.Add(input);
            }
        }

        var result = new List<FolderScan>();
        foreach (var (folder, selected) in folders.OrderBy(pair => pair.Key, InputSelection.Paths))
        {
            token.ThrowIfCancellationRequested();
            var entry = readFolder(folder);
            result.Add(selected == null ? entry : entry with { Groups = entry.Groups.Where(group => group.Sources.Any(selected.Contains)).ToArray() });
        }
        return result;
    }

    private static FolderScan ReadDirectory(string folder, CancellationToken token)
    {
        var entries = new DirectoryInfo(folder).GetFileSystemInfos();
        var existing = entries.CountBy(entry => entry.FullName, Names).ToDictionary(Names);
        var media = entries.OfType<FileInfo>().Select(entry => entry.FullName).Where(IsSupported).Order(InputSelection.Paths);
        var groups = media.GroupBy(GroupKey, Names).ToArray();
        var pairedStems = groups.Where(group => KaraokeCompanions.IsMember(group.First())).Select(group => group.Key).ToHashSet(Names);
        var result = new List<RenameGroup>();
        foreach (var group in groups)
        {
            token.ThrowIfCancellationRequested();
            var sources = group.ToArray();
            string? error = null;
            try
            {
                foreach (string source in sources) RunSession.CheckPlainPath(source);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { error = failure.Message; }
            result.Add(new(sources, error));
        }
        var children = entries.OfType<DirectoryInfo>().Where(entry =>
            !InputSelection.IsExcludedFolder(entry.Name) && (entry.Attributes & FileAttributes.ReparsePoint) == 0)
            .Select(entry => entry.FullName).ToArray();
        return new(folder, existing, pairedStems, result.ToArray(), children);
    }

    private static FilenameRenamePlan Plan(FilenameRenameRequest request, CancellationToken token, IReadOnlyList<FolderScan>? snapshot = null,
        Action<FilenameRenameItem>? onPlanned = null)
    {
        Func<string, string> rename;
        if (request.Cleanup is { } cleanup)
        {
            cleanup.Validate();
            rename = cleanup.CleanStem;
        }
        else if (request.TrackIdSeparator is { } separator)
        {
            if (!Enum.IsDefined(separator)) throw new ArgumentOutOfRangeException(nameof(request.TrackIdSeparator));
            rename = stem => FilenameCleanup.FormatTrackId(stem, separator == TrackIdSeparatorMode.Add);
        }
        else
        {
            var sourcePattern = new KaraokeFilenamePattern(request.SourcePattern);
            var destinationPattern = new KaraokeFilenamePattern(request.DestinationPattern);
            rename = stem =>
            {
                var parts = sourcePattern.Parse(stem);
                if (parts.DiscId is { } disc)
                {
                    if (request.RemoveDiscWhitespace)
                        disc = string.Concat(disc.Where(character => !char.IsWhiteSpace(character)));
                    if (request.UppercaseDisc)
                        disc = disc.ToUpperInvariant();
                    parts = parts with { DiscId = disc };
                }
                return destinationPattern.Format(parts);
            };
        }
        var folders = snapshot ?? Scan(request.Inputs, request.Recurse, folder => ReadDirectory(folder, token), token);
        var items = new List<FilenameRenameItem>();
        foreach (var folder in folders)
        foreach (var group in folder.Groups)
        {
            token.ThrowIfCancellationRequested();
            items.AddRange(PlanGroup(folder, group, rename, useEachStem: request.TrackIdSeparator.HasValue,
                checkLiveDestination: snapshot == null, request.Cleanup));
        }
        var occupiedGroups = items.Where(item => item.Destination != null && item.Issue != null)
            .Select(item => item.Group).ToHashSet(InputSelection.Paths);
        var duplicateGroups = items.Where(item => item.Destination != null)
            .GroupBy(item => GroupKey(item.Destination!), Names)
            .Where(group => group.Select(item => item.Group).Distinct(InputSelection.Paths).Skip(1).Any() ||
                group.Select(item => item.Destination).Distinct(Names).Count() != group.Count())
            .SelectMany(group => group.Select(item => item.Group)).ToHashSet(InputSelection.Paths);
        return new(items.Select(item =>
        {
            token.ThrowIfCancellationRequested();
            var planned = Resolve(item);
            onPlanned?.Invoke(planned);
            return planned;
        }).ToArray());

        FilenameRenameItem Resolve(FilenameRenameItem item)
        {
            if (item.Destination == null) return item;
            if (occupiedGroups.Contains(item.Group))
                return item with { Destination = null, Issue = item.Issue ?? "A companion's destination name is already in use." };
            if (duplicateGroups.Contains(item.Group))
                return item with { Destination = null, Issue = "Multiple inputs would use the same destination name." };
            return request.RenameZipMembers && IsZip(item.Source) ? PlanZip(item, token) : item;
        }
    }

    internal static FilenameRenameItem PlanZip(FilenameRenameItem item, CancellationToken token, bool requireMatchingPair = false)
    {
        try
        {
            string before = RecoveryFingerprint.Hash(item.Source, RecoveryVerificationMode.MetadataOnly);
            var members = ZipFilenameRename.PlanAsync(item.Source, item.Destination!, token, requireMatchingPair).GetAwaiter().GetResult();
            if (RecoveryFingerprint.Hash(item.Source, RecoveryVerificationMode.MetadataOnly) != before)
                throw new IOException("The ZIP changed during preview. Refresh and try again.");
            return item with { ZipMembers = Array.AsReadOnly(members), ZipSourceMetadata = before };
        }
        catch (Exception error) when (ZipRenamePublication.IsItemError(error))
        {
            return item with { Destination = null, Issue = "ZIP member rename unavailable. " + error.Message };
        }
    }

    private static FilenameRenameItem[] PlanGroup(FolderScan folder, RenameGroup group,
        Func<string, string> rename, bool useEachStem, bool checkLiveDestination, FilenameCleanupOptions? cleanup)
    {
        var sources = group.Sources;
        string first = sources[0];
        if (group.Error is { } issue)
            return sources.Select(path => new FilenameRenameItem(path, null, first, issue)).ToArray();
        try
        {
            string stem = rename(Path.GetFileNameWithoutExtension(first));
            return sources.Select(path =>
            {
                string proposed = useEachStem && path != first ? rename(Path.GetFileNameWithoutExtension(path)) : stem;
                string extension = Path.GetExtension(path);
                string target = Path.Combine(folder.Path, MetadataFileNames.ValidateAndAppendExtension(proposed,
                    cleanup?.CleanExtension(extension) ?? extension));
                if (StringComparer.Ordinal.Equals(path, target))
                    return new FilenameRenameItem(path, null, first, cleanup == null ? "Name already matches pattern." : "Name already clean.")
                        { IsUnchanged = true };
                bool occupied = Names.Equals(path, target)
                    ? folder.Existing.GetValueOrDefault(target) > 1
                    : folder.Existing.ContainsKey(target) || (checkLiveDestination && WorkflowMoves.Exists(target));
                bool collision = occupied ||
                    KaraokeCompanions.IsMember(path) && folder.PairedStems.Contains(GroupKey(target)) && !Names.Equals(GroupKey(path), GroupKey(target));
                return new FilenameRenameItem(path, target, first,
                    collision ? "The destination name is already in use." : null);
            }).ToArray();
        }
        catch (Exception error) when (error is FormatException or ArgumentException or IOException or UnauthorizedAccessException
                                      or System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            return sources.Select(path => new FilenameRenameItem(path, null, first, error.Message)).ToArray();
        }
    }

    private static bool IsSupported(string path) => Extensions.Contains(Path.GetExtension(path), Names);

    private static string GroupKey(string path) => KaraokeCompanions.IsMember(path) ? "pair:" + Path.ChangeExtension(path, null) : "file:" + path;
}
