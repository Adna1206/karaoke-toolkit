using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.Tagging;

public sealed partial class KaraokeTaggingService
{
    public static string[] NormalizeInputs(IEnumerable<string> inputs)
    {
        var paths = inputs.Select(p => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(p))).Distinct(InputSelection.Paths).ToArray();
        if (paths.Length == 0) throw new ArgumentException("Select files or folders to tag.");
        foreach (string path in paths)
        {
            RunSession.CheckPlainPath(path);
            if (!Directory.Exists(path) && (!File.Exists(path) || !InputExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)))
                throw new ArgumentException("Select supported media, ZIP, CDG or BIN files: " + path);
            if (path.Split(Path.DirectorySeparatorChar).Any(InputSelection.IsExcludedFolder))
                throw new IOException("Recovery and Damaged folders cannot be tagged.");
        }
        return paths;
    }

    /// <summary>Parses filename-derived tags and reads input fingerprints without modifying media.</summary>
    /// <remarks>Returns applicability and errors per candidate. The plan captures a snapshot of the inputs;
    /// application must still verify that its inputs have not changed.</remarks>
    public Task<IReadOnlyList<TaggingPlanItem>> PlanAsync(IEnumerable<string> inputs, string pattern, bool recurse, CancellationToken token = default)
        => PlanAsync(inputs, pattern, recurse, token, null);

    public Task<IReadOnlyList<TaggingPlanItem>> PlanAsync(IEnumerable<string> inputs, string pattern, bool recurse,
        CancellationToken token, Action<int, int>? report)
        => ReadInputsAsync(inputs, pattern, recurse, token, report);

    public Task<IReadOnlyList<TaggingPlanItem>> ReadInputsAsync(IEnumerable<string> inputs, bool recurse,
        CancellationToken token, Action<int, int>? report, Action<TaggingPlanItem>? onRead = null)
        => ReadInputsAsync(inputs, null, recurse, token, report, onRead);

    private static Task<IReadOnlyList<TaggingPlanItem>> ReadInputsAsync(IEnumerable<string> inputs, string? pattern, bool recurse,
        CancellationToken token, Action<int, int>? report, Action<TaggingPlanItem>? onRead = null)
        => Task.Run(async () =>
        {
            var template = pattern == null ? null : new FilenameTagPattern(pattern);
            var files = new HashSet<string>(InputSelection.Paths);
            foreach (string path in NormalizeInputs(inputs))
                if (Directory.Exists(path))
                {
                    foreach (string folder in ConversionService.EnumerateFolders(path, recurse, token))
                        foreach (string file in InputSelection.ScanEntries(Directory.EnumerateFiles(folder), token))
                            if (InputExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                                files.Add(file);
                }
                else files.Add(path);
            // Selecting the CDG selects its accompanying audio, but never causes duplicate writes.
            foreach (var folder in files.Where(p => Path.GetExtension(p).Equals(".cdg", StringComparison.OrdinalIgnoreCase))
                .GroupBy(p => Path.GetDirectoryName(p)!, InputSelection.Paths))
            {
                await OperationPause.WaitAsync(token);
                var media = InputSelection.ScanEntries(Directory.EnumerateFiles(folder.Key), token)
                    .Where(p => MediaExtensions.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
                    .ToLookup(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase);
                foreach (string cdg in folder)
                {
                    token.ThrowIfCancellationRequested();
                    var audio = media[Path.GetFileNameWithoutExtension(cdg)];
                    if (audio.Count() == 1) { files.Remove(cdg); files.Add(audio.Single()); }
                }
            }
            var result = new List<TaggingPlanItem>();
            report?.Invoke(0, files.Count);
            foreach (string path in files.Order(InputSelection.Paths))
            {
                await OperationPause.WaitAsync(token);
                token.ThrowIfCancellationRequested();
                try
                {
                    RunSession.CheckPlainPath(path);
                    string extension = Path.GetExtension(path).ToLowerInvariant();
                    if (extension is ".bin" or ".cdg") throw new NotSupportedException("BIN and CDG have no standard metadata fields. Tag their audio or a converted media file instead.");
                    string hash = RecoveryFingerprint.Hash(path);
                    var tags = template?.Parse(Path.GetFileNameWithoutExtension(path));
                    KaraokeTags existing;
                    if (extension == ".zip")
                    {
                        string temporary = Path.Combine(Path.GetTempPath(), "KaraokeToolkitTagging", Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(temporary);
                        try
                        {
                            var pair = await KaraokeArchive.ExtractAsync(path, token, temporary);
                            existing = ReadTags(pair.Audio);
                        }
                        finally { Directory.Delete(temporary, true); }
                    }
                    else existing = ReadTags(path);
                    if (hash != RecoveryFingerprint.Hash(path)) throw new IOException("Source changed while previewing.");
                    result.Add(new(path, tags, existing, null, hash));
                }
                catch (Exception error) when (error is not OperationCanceledException)
                { result.Add(new(path, null, null, error.Message, null)); }
                onRead?.Invoke(result[^1]);
                report?.Invoke(result.Count, files.Count);
            }
            return (IReadOnlyList<TaggingPlanItem>)result;
        }, token);

    public static IEnumerable<TaggingPlanItem> Plan(IReadOnlyList<TaggingPlanItem> sources, string pattern)
    {
        var template = new FilenameTagPattern(pattern);
        foreach (var source in sources)
        {
            if (source.Error != null)
            {
                yield return source;
                continue;
            }
            TaggingPlanItem row;
            try { row = source with { Tags = template.Parse(Path.GetFileNameWithoutExtension(source.Path)) }; }
            catch (Exception error) when (error is FormatException or ArgumentException or System.Text.RegularExpressions.RegexMatchTimeoutException)
            { row = source with { Error = error.Message }; }
            yield return row;
        }
    }
}
