using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Naming;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.FileOperations.AlphabeticalGrouping;

public sealed partial class AlphabeticalOrganizer
{
    public Task<AlphabeticalGroupingPlan> PlanAsync(IEnumerable<string> inputs, AlphabeticalOrganizeScope scope,
        CancellationToken token = default, bool ignoreLeadingThe = false, string? trackIdSeparator = null) => Task.Run(() =>
    {
        if (!Enum.IsDefined(scope)) throw new ArgumentOutOfRangeException(nameof(scope));
        var work = Collect(inputs, scope, token, checkAllRecoveryRoots: true, folder => ReadEntries(folder, token), out _);
        bool files = scope == AlphabeticalOrganizeScope.Files;
        return BuildPlan(Groups(work, files && ignoreLeadingThe, files ? trackIdSeparator : null, token), token);
    }, token);

    public sealed class InputSnapshot
    {
        private readonly Dictionary<string, HashSet<string>>? files, folders;
        private readonly string? fileError, folderError;

        internal InputSnapshot(Dictionary<string, HashSet<string>>? files, Dictionary<string, HashSet<string>>? folders,
            string? fileError, string? folderError)
        {
            this.files = files;
            this.folders = folders;
            this.fileError = fileError;
            this.folderError = folderError;
        }

        public AlphabeticalGroupingPlan Plan(AlphabeticalOrganizeScope scope, bool ignoreLeadingThe, string? trackIdSeparator = null,
            CancellationToken token = default, Action<string, string>? onTarget = null)
        {
            var sources = scope switch
            {
                AlphabeticalOrganizeScope.Files => files ?? throw new IOException(fileError),
                AlphabeticalOrganizeScope.Folders => folders ?? throw new IOException(folderError),
                _ => throw new ArgumentOutOfRangeException(nameof(scope))
            };
            bool groupFiles = scope == AlphabeticalOrganizeScope.Files;
            var groups = Groups(sources, groupFiles && ignoreLeadingThe, groupFiles ? trackIdSeparator : null, token);
            return BuildPlan(groups, token, onTarget);
        }
    }

    public Task<InputSnapshot> ReadInputsAsync(IReadOnlyList<string> inputs, CancellationToken token, Action<string, int>? onFolder = null) => Task.Run(() =>
    {
        var listings = new Dictionary<string, FileSystemInfo[]>(Paths);
        var checkedRecoveryRoots = new HashSet<string>(Paths);
        Dictionary<string, HashSet<string>>? files = null, folders = null;
        string? fileError = null, folderError = null;
        try
        {
            files = Collect(inputs, AlphabeticalOrganizeScope.Files, token, checkAllRecoveryRoots: true, ReadDirectory, out _, checkedRecoveryRoots);
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            fileError = error.Message;
        }
        try
        {
            folders = Collect(inputs, AlphabeticalOrganizeScope.Folders, token, checkAllRecoveryRoots: true, ReadDirectory, out _, checkedRecoveryRoots);
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            folderError = error.Message;
        }
        return new InputSnapshot(files, folders, fileError, folderError);

        FileSystemInfo[] ReadDirectory(string folder)
        {
            if (!listings.TryGetValue(folder, out var entries))
            {
                listings[folder] = entries = ReadEntries(folder, token);
                onFolder?.Invoke(folder, entries.Length);
            }
            return entries;
        }
    }, token);

    private Dictionary<string, HashSet<string>> Collect(IEnumerable<string> inputs, AlphabeticalOrganizeScope scope,
        CancellationToken token, bool checkAllRecoveryRoots, Func<string, FileSystemInfo[]> readDirectory, out string[] moveRoots,
        HashSet<string>? checkedRecoveryRoots = null)
    {
        var selected = inputs.Select(p => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(p))).Distinct(Paths).ToArray();
        if (selected.Length == 0) throw new ArgumentException("Select at least one file or folder.");
        foreach (string path in selected)
        {
            RunSession.CheckPlainPath(path);
            if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("Selected input is missing: " + path);
            if (path.Split(Path.DirectorySeparatorChar).Any(InputSelection.IsExcludedFolder))
                throw new IOException("Recovery and Damaged folders cannot be organized: " + path);
        }

        var roots = selected.Where(Directory.Exists).ToHashSet(Paths);
        if (scope == AlphabeticalOrganizeScope.Folders && selected.Any(File.Exists))
            throw new ArgumentException("Select folders to group their immediate subfolders alphabetically.");
        if (scope == AlphabeticalOrganizeScope.Folders && roots.Any(root => roots.Any(parent =>
            !Paths.Equals(parent, root) && WorkflowSession.IsWithin(parent, root))))
            throw new ArgumentException("Select non-overlapping folders when organizing child folders.");
        moveRoots = WorkflowSession.RootsFor(selected);
        IEnumerable<string> recoveryRoots = checkAllRecoveryRoots ? moveRoots : roots;
        foreach (string root in recoveryRoots)
        {
            if (checkedRecoveryRoots?.Contains(root) == true) continue;
            if (recovery.Find(root, true).Count > 0)
                throw new IOException("Recover the interrupted conversion before organizing: " + root);
            checkedRecoveryRoots?.Add(root);
        }
        var work = new Dictionary<string, HashSet<string>>(Paths);
        foreach (string root in roots)
        {
            if (scope == AlphabeticalOrganizeScope.Folders)
            {
                foreach (string entry in readDirectory(root).OfType<DirectoryInfo>().Select(entry => entry.FullName))
                    if (!IsBucket(Path.GetFileName(entry)) && !IsExcluded(entry)) Add(root, entry);
            }
            else
            {
                Visit(root);
            }
        }
        var selectedStems = new Dictionary<string, HashSet<string>>(Paths);
        foreach (string file in selected.Where(File.Exists))
        {
            string parent = Path.GetDirectoryName(file)!;
            if (roots.Contains(parent) || IsBucket(Path.GetFileName(parent))) continue;
            Add(parent, file);
            if (!KaraokeCompanions.IsMember(file)) continue;
            if (!selectedStems.TryGetValue(parent, out var stems))
                selectedStems[parent] = stems = new(StringComparer.OrdinalIgnoreCase);
            stems.Add(Path.GetFileNameWithoutExtension(file));
        }
        // Look for companions of explicitly selected files in one pass per directory.
        foreach (var (parent, stems) in selectedStems)
        foreach (var mate in readDirectory(parent).OfType<FileInfo>())
        {
            token.ThrowIfCancellationRequested();
            if (KaraokeCompanions.IsMember(mate.FullName) && stems.Contains(Path.GetFileNameWithoutExtension(mate.Name)))
                Add(parent, mate.FullName);
        }

        return work;

        void Add(string root, string entry)
        {
            if (!work.TryGetValue(root, out var entries)) work[root] = entries = new(Paths);
            entries.Add(entry);
        }
        void Visit(string folder)
        {
            token.ThrowIfCancellationRequested();
            RunSession.CheckPlainPath(folder);
            var entries = readDirectory(folder);
            foreach (var file in entries.OfType<FileInfo>())
                if (!IsExcluded(file.FullName)) Add(folder, file.FullName);
            foreach (var child in entries.OfType<DirectoryInfo>())
                if (!IsBucket(child.Name) && !IsExcluded(child.FullName) && (child.Attributes & FileAttributes.ReparsePoint) == 0)
                    Visit(child.FullName);
        }
    }

    private static FileSystemInfo[] ReadEntries(string folder, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return new DirectoryInfo(folder).GetFileSystemInfos();
    }

    private static (string Source, string Target)[][] Groups(Dictionary<string, HashSet<string>> work, bool ignoreLeadingThe,
        string? trackIdSeparator, CancellationToken token)
    {
        ValidateTrackIdSeparator(trackIdSeparator);
        return work.OrderBy(pair => pair.Key, Paths).SelectMany(pair =>
            pair.Value.Order(Paths).GroupBy(source => KaraokeCompanions.IsMember(source) ? Path.GetFileNameWithoutExtension(source) : source, Paths)
                .Select(group => group.Select(source =>
                {
                    token.ThrowIfCancellationRequested();
                    return (Source: source, Target: Destination(pair.Key, source, ignoreLeadingThe, trackIdSeparator));
                }).ToArray())).ToArray();
    }

    private static AlphabeticalGroupingPlan BuildPlan((string Source, string Target)[][] groups, CancellationToken token,
        Action<string, string>? onTarget = null)
    {
        var duplicates = groups.SelectMany(group => group).CountBy(move => move.Target, Paths)
            .Where(entry => entry.Value > 1).Select(entry => entry.Key).ToHashSet(Paths);
        var foundIssues = groups.Select(group =>
        {
            token.ThrowIfCancellationRequested();
            string? issue = FindIssue(group, duplicates);
            if (onTarget != null)
                foreach (var move in group) onTarget(move.Source, issue ?? move.Target);
            return issue;
        }).ToArray();
        return new(groups.SelectMany((group, index) => group.Select(move =>
            new AlphabeticalGroupingItem(move.Source, move.Target, foundIssues[index]))).ToArray());
    }

    private static string? FindIssue((string Source, string Target)[] group, HashSet<string> duplicates)
    {
        foreach (var (source, target) in group)
        {
            if (duplicates.Contains(target)) return "Multiple inputs target the same path.";
            if (WorkflowMoves.Exists(target) || File.Exists(Path.GetDirectoryName(target)))
                return "A destination is occupied. The group stays in place.";
            try
            {
                RunSession.CheckPlainPath(source);
                RunSession.CheckPlainPath(target);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return error.Message;
            }
        }
        return null;
    }

    private static bool IsExcluded(string path) => InputSelection.IsExcludedFolder(Path.GetFileName(path)) ||
        Path.GetFileName(path).Equals(".karaoke-run-lease", StringComparison.OrdinalIgnoreCase);
    private static bool IsBucket(string name) => name == "#" || name.Length == 1 && char.ToUpperInvariant(name[0]) is >= 'A' and <= 'Z';
    private static string Destination(string parent, string source, bool ignoreLeadingThe, string? trackIdSeparator)
    {
        string name = Path.GetFileName(source);
        string sortName = trackIdSeparator == null ? name : NameAfterTrackId(name, trackIdSeparator);
        return Path.Combine(parent, Bucket(sortName, ignoreLeadingThe), name);
    }

    private static void ValidateTrackIdSeparator(string? separator)
    {
        if (separator?.Length == 0) throw new ArgumentException("Enter a separator after the Track ID.");
    }

    private static string NameAfterTrackId(string name, string separator)
    {
        string stem = Path.GetFileNameWithoutExtension(name);
        bool whitespace = separator.All(IsHorizontalSpace);
        // Match at the end of a complete ID. A hyphen or space inside the ID may also occur in the separator.
        int start = 0;
        while (start < stem.Length)
        {
            int boundary = whitespace ? stem.IndexOfAny([' ', '\t'], start) : stem.IndexOf(separator, start, StringComparison.Ordinal);
            if (boundary < 0) break;
            if (LeadingTrackId.Parse(stem[..boundary]) is { } id &&
                id.Prefix.Length + id.Separator.Length + id.Digits.Length == boundary)
            {
                string remainder = stem[(boundary + (whitespace ? 1 : separator.Length))..].TrimStart();
                if (remainder.Length > 0) return remainder;
                break;
            }
            start = boundary + 1;
        }
        return name;
    }

    private static bool IsHorizontalSpace(char character) => character is ' ' or '\t';

    private static string Bucket(string name, bool ignoreLeadingThe)
    {
        if (ignoreLeadingThe && name.Length > 4 && name.StartsWith("The", StringComparison.OrdinalIgnoreCase) && char.IsWhiteSpace(name[3]))
        {
            string remainder = name[4..].TrimStart();
            if (remainder.Length > 0) name = remainder;
        }
        char c = char.ToUpperInvariant(name[0]);
        return c is >= 'A' and <= 'Z' ? c.ToString() : "#";
    }
    public static string ApprovalGroup(string path, AlphabeticalOrganizeScope scope) =>
        scope == AlphabeticalOrganizeScope.Files && KaraokeCompanions.IsMember(path)
            ? "pair:" + Path.ChangeExtension(path, null) : "item:" + path;
}
