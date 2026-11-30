using KaraokeToolkit.Core.Archives;

namespace KaraokeToolkit.Core.FileOperations;

/// <summary>Identifies loose audio and CDG files that share a filename stem.</summary>
public static class KaraokeCompanions
{
    private static readonly StringComparer Extensions = StringComparer.OrdinalIgnoreCase;

    internal static bool IsMember(string path) =>
        Extensions.Equals(Path.GetExtension(path), ".cdg") || KaraokeArchive.AudioExtensions.Contains(Path.GetExtension(path), Extensions);

    public static string ApprovalGroup(string source) => IsMember(source)
        ? "pair:" + Path.Combine(Path.GetDirectoryName(source)!, Path.GetFileNameWithoutExtension(source).ToUpperInvariant())
        : "file:" + source;
}
