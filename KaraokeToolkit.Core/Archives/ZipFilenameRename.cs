using SharpCompress.Archives;
using SharpCompress.Archives.Zip;
using SharpCompress.Common;

namespace KaraokeToolkit.Core.Archives;

public sealed record ZipMemberRename(string Source, string Destination);

internal static class ZipFilenameRename
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    internal static async Task<ZipMemberRename[]> PlanAsync(string source, string destination, CancellationToken token,
        bool requireMatchingPair = false)
    {
        token.ThrowIfCancellationRequested();
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        await using var zip = await ZipArchive.OpenAsyncArchive(input, cancellationToken: token);
        var entries = new Dictionary<string, bool>(Names);
        var audio = new List<string>();
        var graphics = new List<string>();
        await foreach (var entry in zip.EntriesAsync.WithCancellation(token))
        {
            if (entry.IsEncrypted || entry.IsSplitAfter || entry.VolumeIndexFirst != entry.VolumeIndexLast)
                throw new NotSupportedException("Encrypted or split ZIPs cannot be renamed internally.");
            if (!string.IsNullOrEmpty(entry.LinkTarget)) throw new NotSupportedException("ZIP links are not supported.");
            string name = EntryName(entry);
            if (!entries.TryAdd(name.TrimEnd('/'), entry.IsDirectory))
                throw new InvalidDataException("Duplicate ZIP path: " + name);
            if (entry.IsDirectory) continue;
            if (entry.Size >= uint.MaxValue) throw new NotSupportedException("ZIP members must be smaller than 4 GiB.");
            if (IsAudio(name)) audio.Add(name);
            if (IsGraphics(name)) graphics.Add(name);
        }
        if (audio.Count != 1 || graphics.Count != 1)
            throw new InvalidDataException("The ZIP must contain exactly one audio file and one CDG file.");
        if (requireMatchingPair && !Names.Equals(Path.GetFileNameWithoutExtension(audio[0]),
            Path.GetFileNameWithoutExtension(graphics[0])))
            throw new InvalidDataException("The ZIP audio and CDG must share a filename stem.");

        var names = new[] { audio[0], graphics[0] };
        var renames = names.Select(name => new ZipMemberRename(name, NewName(name, destination))).ToArray();
        foreach (string name in names) entries.Remove(name);
        foreach (var rename in renames)
            if (!entries.TryAdd(rename.Destination, false))
                throw new InvalidDataException("The new ZIP member name is already in use: " + rename.Destination);
        foreach (string name in entries.Keys)
            for (int i = name.IndexOf('/'); i >= 0; i = name.IndexOf('/', i + 1))
                if (entries.TryGetValue(name[..i], out bool directory) && !directory)
                    throw new InvalidDataException("Conflicting ZIP paths: " + name);
        return renames;
    }

    internal static bool IsValid(ZipMemberRename[] renames, string destination) =>
        renames is [var audio, var graphics] && audio != null && graphics != null &&
        IsAudio(audio.Source) && IsGraphics(graphics.Source) &&
        renames.All(rename => ArchiveZipConverter.SafeName(rename.Source, false) == rename.Source &&
            NewName(rename.Source, destination) == rename.Destination);

    internal static string EntryName(IEntry entry)
    {
        string name = entry.Key ?? throw new InvalidDataException("A ZIP member has no name.");
        string safe = ArchiveZipConverter.SafeName(name, entry.IsDirectory);
        if (name != safe) throw new InvalidDataException("The ZIP contains a nonstandard member path: " + name);
        return safe;
    }

    private static bool IsAudio(string name) => KaraokeArchive.AudioExtensions.Contains(Path.GetExtension(name), Names);
    private static bool IsGraphics(string name) => Names.Equals(Path.GetExtension(name), ".cdg");

    private static string NewName(string name, string destination) => ArchiveZipConverter.SafeName(
        name[..(name.LastIndexOf('/') + 1)] + Path.GetFileNameWithoutExtension(destination) + Path.GetExtension(name), false);
}
