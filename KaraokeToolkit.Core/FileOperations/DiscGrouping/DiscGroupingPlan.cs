using KaraokeToolkit.Core.FileOperations.FilenameRenaming;

namespace KaraokeToolkit.Core.FileOperations.DiscGrouping;

public sealed record DiscGroupingOptions(bool NormalizeFolders = true, bool NormalizeFiles = false,
    string? FilenamePattern = null, bool UppercaseDisc = false, bool RenameZipMembers = true)
{
    internal DiscGroupingRequest ForInputs(IReadOnlyList<string> inputs, bool recurse) =>
        new(inputs, recurse, NormalizeFolders, NormalizeFiles, FilenamePattern, UppercaseDisc, RenameZipMembers);
}

public sealed record DiscGroupingRequest(IReadOnlyList<string> Inputs, bool Recurse = false,
    bool NormalizeFolders = true, bool NormalizeFiles = false, string? FilenamePattern = null, bool UppercaseDisc = false,
    bool RenameZipMembers = true)
{
    internal bool RewriteZipMembers => NormalizeFiles && RenameZipMembers;
}

public sealed record DiscGroupingPlan(IReadOnlyList<FilenameRenameItem> Items);
