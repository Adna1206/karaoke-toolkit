using System.Text.Json;
using KaraokeToolkit.Core.Conversion;

namespace KaraokeToolkit.Core.Recovery;

/// <summary>Advertise interrupted work to other clients of the same library.
/// Only relative paths under the selected share can be followed from a shared index.</summary>
internal static class SharedRecoveryIndex
{
    private sealed record Entry(string? Journal, string[] Folders, string? RequiredMachine);

    internal static string[] Folders(ConversionRequest request) => string.IsNullOrEmpty(request.OutputFolder)
        ? [request.Folder] : [request.Folder, request.OutputFolder];

    // A local drive on another machine could contain entirely different files.
    internal static string? RequiredMachine(IReadOnlyList<string> folders) =>
        folders.Select(SharedStorage.Root).Distinct(InputSelection.Paths).Skip(1).Any()
            ? Environment.MachineName : null;

    internal static void ValidateScope(string journal, string[] folders, string? machine)
    {
        CheckMachine(machine);
        if (machine == null && SharedStorage.Root(Path.GetDirectoryName(journal)!) is { } root &&
            folders.Any(folder => !WorkflowSession.IsWithin(root, folder)))
            throw new IOException("The saved job points outside its shared library.");
    }

    private static void CheckMachine(string? machine)
    {
        if (machine != null && !StringComparer.OrdinalIgnoreCase.Equals(machine, Environment.MachineName))
            throw new IOException($"This job spans storage locations. Recover it on {machine}.");
    }

    private static string DirectoryFor(string root) => Path.Combine(root, SharedStorage.DirectoryName);
    private static string Name(string journal) => Path.GetFileName(Path.GetDirectoryName(journal)) + ".json";

    internal static void Register(string journal, IReadOnlyList<string> folders)
    {
        var groups = folders.GroupBy(SharedStorage.Root, InputSelection.Paths).ToArray();
        foreach (var group in groups)
        {
            if (group.Key is not { } root) continue;
            string directory = DirectoryFor(root);
            RunSession.CheckPlainPath(directory);
            Directory.CreateDirectory(directory);
            string? relative = WorkflowSession.IsWithin(root, journal) ? Path.GetRelativePath(root, journal) : null;
            var entry = new Entry(relative, group.Select(folder => Path.GetRelativePath(root, folder)).ToArray(),
                groups.Length > 1 ? Environment.MachineName : null);
            string index = Path.Combine(directory, Name(journal));
            RunSession.CheckPlainEntry(index);
            RunSession.CheckPlainEntry(index + ".tmp");
            DurableJson.Write(index, entry);
        }
    }

    internal static void Remove(string journal, IEnumerable<string> folders)
    {
        foreach (string root in folders.Select(SharedStorage.Root).OfType<string>().Distinct(InputSelection.Paths))
        {
            string index = Path.Combine(DirectoryFor(root), Name(journal));
            if (RunSession.CheckPlainPath(index) != null) DurableJson.Delete(index);
        }
    }

    internal static void Collect(string[] scope, HashSet<string> paths, HashSet<string> shared, CancellationToken token)
    {
        foreach (string root in scope.Select(SharedStorage.Root).OfType<string>().Distinct(InputSelection.Paths))
        {
            string directory = DirectoryFor(root);
            if (RunSession.CheckPlainPath(directory) == null) continue;
            foreach (string index in Directory.EnumerateFiles(directory, ".karaoke-job-*.json"))
            {
                token.ThrowIfCancellationRequested();
                string Resolve(string relative)
                {
                    if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
                        throw new IOException("Invalid shared recovery path: " + index);
                    string path = Path.GetFullPath(relative, root);
                    if (!WorkflowSession.IsWithin(root, path))
                        throw new IOException("Shared recovery path leaves the library: " + index);
                    return path;
                }
                Entry? entry;
                try
                {
                    RunSession.CheckPlainEntry(index);
                    using var input = new FileStream(index, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    entry = JsonSerializer.Deserialize<Entry>(input);
                }
                catch (FileNotFoundException) { continue; } // A peer finished after enumeration.
                catch (JsonException e) { throw new IOException("Invalid shared recovery index: " + index, e); }
                if (entry?.Folders is not { Length: > 0 }) throw new IOException("Empty shared recovery index: " + index);
                if (!entry.Folders.Select(Resolve).Any(folder => scope.Any(selected =>
                    WorkflowSession.IsWithin(folder, selected) || WorkflowSession.IsWithin(selected, folder)))) continue;
                CheckMachine(entry.RequiredMachine);
                if (entry.Journal == null)
                {
                    if (paths.Any(path => Name(path) == Path.GetFileName(index) && File.Exists(path))) continue;
                    throw new IOException("This folder has pending work with a journal outside this share. Recover it from the original computer: " + index);
                }
                string journal = Resolve(entry.Journal);
                if (Path.GetFileName(journal) is not ("run.json" or "workflow.json") || Name(journal) != Path.GetFileName(index))
                    throw new IOException("Mismatched shared recovery journal: " + index);
                if (RunSession.CheckPlainPath(journal) == null && File.Exists(index))
                    throw new IOException("Shared recovery journal is unavailable: " + journal);
                paths.Add(journal);
                shared.Add(journal);
            }
        }
    }
}
