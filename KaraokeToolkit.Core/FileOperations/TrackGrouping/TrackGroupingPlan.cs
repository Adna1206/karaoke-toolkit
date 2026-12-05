namespace KaraokeToolkit.Core.FileOperations.TrackGrouping;

public sealed record TrackGroupingItem(string Source, string Destination, bool IsDirectory)
{
    public string? DestinationRoot { get; init; }
}

public sealed record TrackGroupingIssue(string Source, string Message, bool IsConflict);

public sealed record TrackGroupingPlan(IReadOnlyList<TrackGroupingItem> Items, IReadOnlyList<TrackGroupingIssue> Issues);
