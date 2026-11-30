namespace KaraokeToolkit.Core.FileOperations.AlphabeticalGrouping;

public sealed record AlphabeticalGroupingItem(string Source, string Destination, string? Issue = null)
{
    public bool CanApply => Issue == null;
}

/// <summary>Proposed alphabetical moves and the issues that prevent individual groups from moving.</summary>
public sealed record AlphabeticalGroupingPlan(IReadOnlyList<AlphabeticalGroupingItem> Items);
