using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.Archives;

/// <summary>Central directory snapshot. Payload verification stays in the staged conversion.</summary>
public sealed class ZipRepackSource
{
    private readonly ZipFilenameRename.ZipContents contents;
    private readonly string metadata;

    private ZipRepackSource(string source, ZipFilenameRename.ZipContents contents, string metadata)
    {
        Source = source;
        this.contents = contents;
        this.metadata = metadata;
    }

    public string Source { get; }
    public int EntryCount => contents.Entries.Count;
    private const string NoPairMessage = "Names kept. Renaming requires exactly one audio file and one CDG.";

    public static async Task<ZipRepackSource> ReadAsync(string source, CancellationToken token)
    {
        string before = RecoveryFingerprint.Hash(source, RecoveryVerificationMode.MetadataOnly);
        var contents = await ZipFilenameRename.ReadAsync(source, token, repack: true);
        var snapshot = new ZipRepackSource(source, contents, before);
        snapshot.CheckUnchanged();
        return snapshot;
    }

    public void CheckUnchanged()
    {
        if (RecoveryFingerprint.Hash(Source, RecoveryVerificationMode.MetadataOnly) != metadata)
            throw new IOException($"The ZIP changed. Refresh the preview before repacking {Source}.");
    }

    public ZipRepackPlan Plan(ConversionOptions options) =>
        Plan(contents, Source, new(OperationId.RepackZip, Path.GetDirectoryName(Source)!, options));

    internal static ZipRepackPlan Plan(ZipFilenameRename.ZipContents contents, string source, ConversionRequest request)
    {
        string destination = ConversionOutputNames.Known(source, request)[0];
        if (!request.Options.RenameRepackMembers) return new(destination, [], null);
        return contents.HasPair
            ? new(destination, contents.RenamePair(destination), null)
            : new(destination, [], NoPairMessage);
    }

    public IEnumerable<ZipMemberRename> Members(IReadOnlyList<ZipMemberRename> changes)
    {
        foreach (var (path, directory) in contents.Entries)
        {
            string name = directory ? path + "/" : path;
            yield return changes.FirstOrDefault(change => change.Source == name) ?? new(name, name);
        }
    }
}

public sealed record ZipRepackPlan(string Destination, ZipMemberRename[] Changes, string? Warning);
