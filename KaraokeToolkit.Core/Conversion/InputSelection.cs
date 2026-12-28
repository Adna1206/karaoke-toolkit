using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Audio;
using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Recovery;
using Action = KaraokeToolkit.Core.Execution.OperationId;

namespace KaraokeToolkit.Core.Conversion;

public sealed record SelectionBatch(string Folder, IReadOnlyList<string> Sources);

/// <summary>Expands folders but keeps explicitly selected files scoped to their own source groups.</summary>
public static class InputSelection
{
    public static readonly string[] Extensions = [".zip", ".bin", ".cdg", ".mp3", ".ogg", ".wav", ".flac", ".ape", ".wma", ".aif", ".aiff", ".m4a", ".wv"];
    internal static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Returns distinct absolute inputs after rejecting missing, unsupported or protected paths.</summary>
    /// <remarks>Uses platform-specific path comparison; does not expand folders or modify files.</remarks>
    public static string[] Normalize(IEnumerable<string> paths)
        => Normalize(paths, allowKma: false);

    public static string[] Normalize(IEnumerable<string> paths, bool allowKma)
        => Normalize(paths, allowKma, CancellationToken.None);

    private static string[] Normalize(IEnumerable<string> paths, bool allowKma, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var selected = ScanEntries(paths, token).Select(p => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(p))).Distinct(Paths).ToArray();
        if (selected.Length == 0)
            throw new ArgumentException("Select at least one file or folder.");
        foreach (string path in selected)
        {
            token.ThrowIfCancellationRequested();
            RunSession.CheckPlainPath(path);
            if (!Directory.Exists(path) && !File.Exists(path))
                throw new FileNotFoundException("Selected input is missing: " + path);
            string extension = Path.GetExtension(path);
            if (File.Exists(path) && !Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase) && !ArchiveZipConverter.IsInput(path) &&
                !(allowKma && extension.Equals(".kma", StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Unsupported input file: " + path);
            if (path.Split(Path.DirectorySeparatorChar).Any(IsExcludedFolder))
                throw new IOException("Recovery and Damaged folders cannot be used as input: " + path);
        }
        return selected;
    }

    internal static bool IsExcludedFolder(string name) => name.StartsWith(".karaoke-job-", StringComparison.OrdinalIgnoreCase) || name.Equals("Damaged", StringComparison.OrdinalIgnoreCase);

    /// <summary>Extensions accepted for explicit conversion file selections. An empty list means folders only.</summary>
    public static IReadOnlyList<string> ConversionFileExtensions(OperationId action) => action switch
    {
        Action.ZipToBin or Action.ZipToAudioG or Action.RepackZip => [".zip"],
        Action.BinToZip or Action.BinToAudioG => [".bin"],
        Action.KmaToMp3G => [".kma"],
        Action.AudioGToBin or Action.AudioGToZip or Action.LosslessGToMp3G => [".cdg", .. KaraokeArchive.AudioExtensions],
        Action.KaraokeToVideo => [".bin", ".zip", ".cdg", .. KaraokeArchive.AudioExtensions],
        Action.ArchiveToZip => ArchiveZipConverter.Extensions,
        Action.CleanUpFilenames or Action.ChangeTrackIdSeparator or Action.CreateCueAndTextFiles => [],
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    /// <summary>Builds per-folder source groups for an operation, expanding folders within the requested scope.</summary>
    /// <remarks>Explicit audio/CDG selections map to their source group rather than selecting every sibling.
    /// Folder-only maintenance rejects individual file selections. Planning does not publish outputs.</remarks>
    public static IReadOnlyList<SelectionBatch> Plan(OperationId action, IEnumerable<string> paths, bool recurse)
        => Plan(action, paths, recurse, CancellationToken.None);

    public static IReadOnlyList<SelectionBatch> Plan(OperationId action, IEnumerable<string> paths, bool recurse, CancellationToken token)
    {
        string[] selected = Normalize(paths, allowKma: action == Action.KmaToMp3G, token);
        var fileExtensions = ConversionFileExtensions(action);
        bool maintenance = fileExtensions.Count == 0;
        if (maintenance && selected.Any(File.Exists))
            throw new ArgumentException("Filename cleanup and CUE/TXT creation work on whole folders. Select folders for this action.");
        bool usesGraphicsSource = SourceExtension(action) == ".cdg";
        var sources = new HashSet<string>(Paths);
        foreach (string path in selected)
        {
            token.ThrowIfCancellationRequested();
            if (Directory.Exists(path))
            {
                foreach (string folder in ConversionService.EnumerateFolders(path, recurse, token))
                {
                    if (maintenance)
                        sources.Add(folder);
                    else
                        foreach (string file in EnumerateSourceFiles(folder, action, token))
                            sources.Add(file);
                }
            }
            else
            {
                if (!fileExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                    throw new ArgumentException($"This action requires {string.Join(", ", fileExtensions)} inputs: {path}");
                string source = path;
                if (usesGraphicsSource && (KaraokeArchive.AudioExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) || LosslessAudioTranscoder.IsCandidate(path)))
                    source = ScanEntries(Directory.EnumerateFiles(Path.GetDirectoryName(path)!), token)
                        .FirstOrDefault(p => Path.GetExtension(p).Equals(".cdg", StringComparison.OrdinalIgnoreCase) &&
                            Path.GetFileNameWithoutExtension(p).Equals(Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase))
                        ?? Path.ChangeExtension(path, ".cdg");
                sources.Add(source);
            }
        }
        var plans = sources.Order(Paths).GroupBy(p => maintenance ? p : Path.GetDirectoryName(p)!, Paths)
            .Select(group => new SelectionBatch(group.Key, group.ToArray())).ToArray();
        token.ThrowIfCancellationRequested();
        return plans;
    }

    internal static IEnumerable<string> EnumerateSourceFiles(string folder, OperationId action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string extension = SourceExtension(action);
        return ScanEntries(Directory.EnumerateFiles(folder), token).Where(path => action switch
        {
            Action.KaraokeToVideo => ConversionService.IsVideoSource(path),
            Action.ArchiveToZip => ArchiveZipConverter.IsInput(path),
            _ => Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase)
        });
    }

    private static string SourceExtension(OperationId action) => action switch
    {
        Action.AudioGToBin or Action.AudioGToZip or Action.LosslessGToMp3G or Action.KaraokeToVideo => ".cdg",
        Action.RepackZip or Action.ZipToAudioG or Action.ZipToBin => ".zip",
        Action.KmaToMp3G => ".kma",
        _ => ".bin"
    };

    internal static IEnumerable<string> ScanEntries(IEnumerable<string> entries, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var iterator = entries.GetEnumerator();
        while (iterator.MoveNext())
        {
            OperationPause.Wait(token);
            token.ThrowIfCancellationRequested();
            yield return iterator.Current;
            token.ThrowIfCancellationRequested();
        }
        token.ThrowIfCancellationRequested();
    }

    internal static IEnumerable<(string File, string Root)> Media(IEnumerable<string> paths, bool recurse, CancellationToken token)
    {
        var selected = Normalize(paths, allowKma: false, token);
        var files = new Dictionary<string, string>(Paths);
        // Broad folder selections establish the relative paths used for quarantine.
        foreach (string root in selected.Where(Directory.Exists).OrderBy(p => p.Length))
            foreach (string folder in ConversionService.EnumerateFolders(root, recurse, token))
                foreach (string file in ScanEntries(Directory.EnumerateFiles(folder), token))
                    if (Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                        files.TryAdd(file, root);
        foreach (string file in selected.Where(File.Exists))
            files.TryAdd(file, Path.GetDirectoryName(file)!);
        return files.OrderBy(p => p.Key, Paths).Select(p => (p.Key, p.Value));
    }
}
