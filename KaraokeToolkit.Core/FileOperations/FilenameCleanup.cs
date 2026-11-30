using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.FileOperations;

/// <summary>Normalizes local karaoke filenames as a group, retaining audio/CDG basename pairing.</summary>
internal static partial class FilenameCleanup
{
    internal static async Task<ConversionFileResult> RunAsync(string folder, OperationId operation, CancellationToken token)
    {
        var changed = PlanChanges(folder, operation);
        if (changed.Length == 0)
            return NoChanges(folder, operation);
        using var transaction = new FileTransaction(folder);
        // Copy into separate input directory, then stage final names; this also handles case-only renames.
        var staged = new List<string>();
        foreach (var pair in changed)
        {
            token.ThrowIfCancellationRequested();
            string copy = await transaction.CopyInputAsync(pair.Source, token);
            string renamed = Path.Combine(transaction.Workspace, Guid.NewGuid().ToString("N"));
            File.Move(copy, renamed);
            staged.Add(renamed);
        }
        for (int i = 0; i < staged.Count; i++)
        {
            string output = Path.Combine(transaction.Workspace, Path.GetFileName(changed[i].Destination));
            File.Move(staged[i], output);
            staged[i] = output;
        }
        var published = transaction.Commit(staged, changed.Select(p => p.Source).ToArray(), OverwritePolicy.Fail, token);
        return new(folder, ConversionStatus.Succeeded, published, $"Renamed {changed.Length} files.");
    }
}
