using System.Globalization;
using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Naming;

namespace KaraokeToolkit.Core.FileOperations;

internal static partial class FilenameCleanup
{
    internal static string FormatTrackId(string filename, bool addSeparator)
    {
        if (LeadingTrackId.Parse(Path.GetFileNameWithoutExtension(filename)) is not { } id ||
            id.Separator is not ("" or "-"))
            return filename;

        bool hasSeparator = id.Separator.Length != 0;
        if (addSeparator)
            return hasSeparator ? filename : filename.Insert(id.SeparatorIndex, "-");
        return hasSeparator ? filename.Remove(id.SeparatorIndex, id.Separator.Length) : filename;
    }

    internal static string Clean(string filename)
    {
        string extension = Path.GetExtension(filename).ToLowerInvariant();
        string stem = CultureInfo.CurrentCulture.TextInfo.ToTitleCase(Path.GetFileNameWithoutExtension(filename).Replace('_', ' ').ToLower(CultureInfo.CurrentCulture));
        int space = stem.IndexOf(' ');
        // Retain the original convention: the first token is an uppercase disc identifier.
        stem = space < 0 ? stem : stem[..space].ToUpper(CultureInfo.CurrentCulture) + " " + stem[(space + 1)..].Trim();
        if (string.IsNullOrWhiteSpace(stem))
            throw new InvalidDataException("Filename has no usable title.");
        return stem + extension;
    }

    internal static ConversionFileResult Plan(string folder, OperationId operation)
    {
        var changed = PlanChanges(folder, operation);
        return changed.Length == 0
            ? NoChanges(folder, operation)
            : new(folder, ConversionStatus.Succeeded, changed.Select(pair => pair.Destination).ToArray(),
                $"Planned rename of {changed.Length} files.");
    }

    private static (string Source, string Destination)[] PlanChanges(string folder, OperationId operation)
    {
        var files = Directory.GetFiles(folder).Where(p => KaraokeArchive.AudioExtensions.Concat([".cdg", ".bin", ".zip"]).Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase)).ToArray();
        var destinations = files.Select(p => Path.Combine(folder, Rename(Path.GetFileName(p)))).ToArray();
        if (destinations.Distinct(StringComparer.OrdinalIgnoreCase).Count() != destinations.Length)
            throw new IOException("Cleanup would give multiple files the same name; no files were renamed.");
        var changed = files.Select((p, i) => (Source: p, Destination: destinations[i])).Where(p => p.Source != p.Destination).ToArray();
        if (changed.Any(pair => Directory.Exists(pair.Destination)))
            throw new IOException("A rename destination is an existing folder; no files were renamed.");
        return changed;

        string Rename(string name) => operation switch
        {
            OperationId.CleanUpFilenames => Clean(name),
            OperationId.AddTrackIdSeparator => FormatTrackId(name, addSeparator: true),
            OperationId.RemoveTrackIdSeparator => FormatTrackId(name, addSeparator: false),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
    }

    private static ConversionFileResult NoChanges(string folder, OperationId operation) =>
        new(folder, ConversionStatus.Skipped, [], operation == OperationId.CleanUpFilenames
            ? "Names already clean." : "No filenames need a track ID separator change.");
}
