using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Naming;

namespace KaraokeToolkit.Core.FileOperations.FilenameRenaming;

public sealed record FilenameRenameOptions(string SourcePattern = KaraokeFilenamePattern.DiscIdTrackArtistTitle,
    string DestinationPattern = KaraokeFilenamePattern.DiscIdTrackArtistTitle,
    bool RemoveDiscWhitespace = FilenameRenameRequest.DefaultRemoveDiscWhitespace, bool UppercaseDisc = true,
    bool RenameZipMembers = false)
{
    internal FilenameRenameRequest ForInputs(IReadOnlyList<string> inputs, bool recurse) =>
        new(inputs, SourcePattern, DestinationPattern, RemoveDiscWhitespace, recurse, UppercaseDisc, RenameZipMembers);
}

public sealed record FilenameRenameRequest(IReadOnlyList<string> Inputs, string SourcePattern, string DestinationPattern,
    bool RemoveDiscWhitespace = FilenameRenameRequest.DefaultRemoveDiscWhitespace, bool Recurse = false, bool UppercaseDisc = true,
    bool RenameZipMembers = false, TrackIdSeparatorMode? TrackIdSeparator = null, FilenameCleanupOptions? Cleanup = null)
{
    public const bool DefaultRemoveDiscWhitespace = true;
}

public sealed record FilenameRenameItem(string Source, string? Destination, string Group, string? Issue = null)
{
    public IReadOnlyList<ZipMemberRename> ZipMembers { get; init; } = [];
    public bool IsUnchanged { get; init; }
    internal string? ZipSourceMetadata { get; init; }
}

public sealed record FilenameRenamePlan(IReadOnlyList<FilenameRenameItem> Items)
{
    public bool CanApply => Items.Any(item => item.Destination != null);
}
