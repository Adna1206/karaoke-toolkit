using System.Text.RegularExpressions;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;
using KaraokeToolkit.Core.Naming;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.FileOperations.DiscGrouping;

public sealed partial class DiscGroupingService
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    public static DiscGroupingPlan Plan(DiscGroupingRequest request, FilenameRenameService.InputSnapshot snapshot,
        CancellationToken token = default, Action<FilenameRenameItem>? onPlanned = null)
    {
        var pattern = new KaraokeFilenamePattern(request.FilenamePattern ?? KaraokeFilenamePattern.DiscIdTrackArtistTitle);
        var destinations = new Dictionary<string, Dictionary<string, int>>(InputSelection.Paths);
        var items = new List<FilenameRenameItem>();
        foreach (var folder in snapshot.Folders(request.Recurse))
        foreach (var group in folder.Groups)
        {
            token.ThrowIfCancellationRequested();
            var planned = PlanGroup(folder.Path, group);
            items.AddRange(planned);
            if (onPlanned != null)
                foreach (var item in planned) onPlanned(item);
        }

        var duplicates = items.Where(item => item.Destination != null)
            .GroupBy(item => KaraokeCompanions.ApprovalGroup(item.Destination!), Names)
            .Where(group => group.Select(item => item.Group).Distinct(InputSelection.Paths).Skip(1).Any() ||
                group.Select(item => item.Destination).Distinct(Names).Count() != group.Count())
            .SelectMany(group => group.Select(item => item.Group)).ToHashSet(InputSelection.Paths);
        return new(items.Select(item => duplicates.Contains(item.Group)
            ? item with { Destination = null, Issue = "Multiple inputs would use the same destination name." }
            : item).ToArray());

        FilenameRenameItem[] PlanGroup(string folder, FilenameRenameService.RenameGroup group)
        {
            string first = group.Sources[0];
            FilenameRenameItem[] Skip(string issue) => group.Sources.Select(source => new FilenameRenameItem(source, null, first, issue)).ToArray();
            if (group.Error != null) return Skip(group.Error);
            try
            {
                string firstStem = Path.GetFileNameWithoutExtension(first);
                var (disc, _) = ReadDisc(firstStem, pattern, automatic: request.FilenamePattern == null);
                string normalized = NormalizeDisc(disc, request.UppercaseDisc);
                string folderName = MetadataFileNames.ValidateAndAppendExtension(request.NormalizeFolders ? normalized : disc, "");
                if (InputSelection.IsExcludedFolder(folderName)) return Skip("The Disc ID names a protected folder.");
                string parent = Path.GetFileName(folder);
                // A disc folder is already a suitable home for its tracks. Avoid making a second disc folder inside it.
                bool alreadyGrouped = Names.Equals(NormalizeDisc(parent), normalized);
                string destination = alreadyGrouped ? folder : Path.Combine(folder, folderName);
                var existing = ReadDestination(destination);
                var planned = new List<FilenameRenameItem>();
                var sources = group.Sources.ToHashSet(InputSelection.Paths);
                foreach (string source in group.Sources)
                {
                    string filename = Path.GetFileName(source);
                    if (request.NormalizeFiles)
                    {
                        string stem = Path.GetFileNameWithoutExtension(source);
                        var (sourceDisc, start) = ReadDisc(stem, pattern, automatic: request.FilenamePattern == null);
                        stem = stem[..start] + NormalizeDisc(sourceDisc, request.UppercaseDisc) + stem[(start + sourceDisc.Length)..];
                        filename = MetadataFileNames.ValidateAndAppendExtension(stem, Path.GetExtension(source));
                    }
                    string target = Path.Combine(destination, filename);
                    bool same = StringComparer.Ordinal.Equals(source, target);
                    bool caseOnly = !same && Names.Equals(source, target);
                    if (!same && existing.GetValueOrDefault(filename) > (caseOnly ? 1 : 0) ||
                        KaraokeCompanions.IsMember(source) && existing.ContainsKey("pair:" + Path.GetFileNameWithoutExtension(filename)) &&
                        !caseOnly && !sources.Contains(target))
                        return Skip("A destination filename or companion is already in use.");

                    var item = new FilenameRenameItem(source, target, first);
                    if (request.RewriteZipMembers && FilenameRenameService.IsZip(source))
                    {
                        item = FilenameRenameService.PlanZip(item, token, requireMatchingPair: true);
                        if (item.Destination == null) return [item];
                        if (same && item.ZipMembers.All(member => member.Source == member.Destination))
                            item = item with { ZipSourceMetadata = null };
                    }
                    planned.Add(same && item.ZipSourceMetadata == null
                        ? item with { Destination = null, Issue = "Already in the Disc ID folder with the requested filename." }
                        : item);
                }
                return planned.ToArray();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or ArgumentException or RegexMatchTimeoutException)
            {
                return Skip(error.Message);
            }
        }

        Dictionary<string, int> ReadDestination(string path)
        {
            if (destinations.TryGetValue(path, out var names)) return names;
            names = new(Names);
            FileAttributes? attributes = RunSession.CheckPlainPath(path);
            if (attributes != null)
            {
                if ((attributes & FileAttributes.Directory) == 0) throw new IOException("A file occupies the Disc ID folder path.");
                foreach (string entry in Directory.EnumerateFileSystemEntries(path))
                {
                    token.ThrowIfCancellationRequested();
                    string filename = Path.GetFileName(entry);
                    names[filename] = names.GetValueOrDefault(filename) + 1;
                    if (KaraokeCompanions.IsMember(entry)) names.TryAdd("pair:" + Path.GetFileNameWithoutExtension(entry), 1);
                }
            }
            return destinations[path] = names;
        }
    }

    private static (string Disc, int Start) ReadDisc(string stem, KaraokeFilenamePattern pattern, bool automatic)
    {
        var parts = pattern.Parse(stem, out int start);
        if (parts.DiscId is not { } disc)
            throw new FormatException("Choose a filename pattern containing %DISC%.");
        if (automatic && LeadingTrackId.Parse(disc, allowSuffix: true) == null)
            throw new FormatException("Disc and track are ambiguous. Choose the filename pattern that matches this library.");
        return (disc, start);
    }

    private static string NormalizeDisc(string disc, bool uppercase = false)
    {
        if (LeadingTrackId.Parse(disc, allowSuffix: true) is { Separator.Length: > 0 } id)
            disc = disc.Remove(id.SeparatorIndex, id.Separator.Length);
        return uppercase ? disc.ToUpperInvariant() : disc;
    }
}
