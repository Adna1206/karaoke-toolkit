using KaraokeToolkit.Core.Conversion;

namespace KaraokeToolkit.Core.FileOperations.Flattening;

public sealed record FlattenPlanMove(string Root, string Source, string Destination, bool IsDirectory, string Group);

internal sealed record FlattenCleanup(string Root, string Folder, string[] Entries);

/// <summary>Final destination paths and conditional empty-folder cleanup for a single depth.</summary>
public sealed class FlattenPlan
{
    internal FlattenPlan(string[] roots, int? levels, List<FlattenPlanMove> moves,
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
    public IReadOnlyList<FlattenPlanMove> Moves { get; }
    public IReadOnlyList<ConversionFileResult> Issues { get; }

    public IReadOnlyList<string> FoldersToRemove(IReadOnlySet<string> selectedGroups) =>
        Removals(Moves.Where(move => selectedGroups.Contains(move.Group)).ToArray());

    internal IReadOnlyList<string> Removals(IReadOnlyList<FlattenPlanMove> approved)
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
