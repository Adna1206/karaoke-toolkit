using KaraokeToolkit.Core.Archives;

namespace KaraokeToolkit.Core.FileOperations.FilenameRenaming;

public sealed record FilenameRenameRequest(IReadOnlyList<string> Inputs, string SourcePattern, string DestinationPattern,
    bool RemoveDiscWhitespace = FilenameRenameRequest.DefaultRemoveDiscWhitespace, bool Recurse = false, bool UppercaseDisc = true,
    bool RenameZipMembers = false)
{
    public const bool DefaultRemoveDiscWhitespace = true;
}

public sealed record FilenameRenameItem(string Source, string? Destination, string Group, string? Issue = null)
{
    public IReadOnlyList<ZipMemberRename> ZipMembers { get; init; } = [];
    internal string? ZipSourceMetadata { get; init; }
}

public sealed record FilenameRenamePlan(IReadOnlyList<FilenameRenameItem> Items)
{
    public bool CanApply => Items.Any(item => item.Destination != null);
}
