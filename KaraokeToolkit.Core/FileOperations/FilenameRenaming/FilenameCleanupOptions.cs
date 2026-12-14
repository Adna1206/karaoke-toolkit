using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using KaraokeToolkit.Core.Naming;

namespace KaraokeToolkit.Core.FileOperations.FilenameRenaming;

[JsonConverter(typeof(JsonStringEnumConverter<UnderscoreReplacement>))]
public enum UnderscoreReplacement { Keep, Space, Apostrophe, Remove }

[JsonConverter(typeof(JsonStringEnumConverter<FilenameCase>))]
public enum FilenameCase { Keep, Uppercase, Lowercase }

[JsonConverter(typeof(JsonStringEnumConverter<TitleCaseMode>))]
public enum TitleCaseMode { Keep, Title, Uppercase, Lowercase }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed partial record FilenameCleanupOptions
{
    public UnderscoreReplacement Underscores { get; init; } = UnderscoreReplacement.Space;
    public TitleCaseMode LetterCase { get; init; } = TitleCaseMode.Title;
    public FilenameCase TrackIdCase { get; init; } = FilenameCase.Uppercase;
    public FilenameCase ExtensionCase { get; init; } = FilenameCase.Lowercase;
    public bool CollapseSpaces { get; init; } = true;
    public bool TrimWhitespace { get; init; } = true;
    public bool NormalizeSeparators { get; init; }
    public bool PreserveUppercase { get; init; }
    public bool RenameZipMembers { get; init; }

    public void Validate()
    {
        if (!Enum.IsDefined(Underscores) || !Enum.IsDefined(LetterCase) ||
            !Enum.IsDefined(TrackIdCase) || !Enum.IsDefined(ExtensionCase))
            throw new ArgumentException("Unknown filename cleanup setting.");
    }

    public FilenameRenameRequest ForInputs(IReadOnlyList<string> inputs, bool recurse) =>
        new(inputs, "", "", Recurse: recurse, RenameZipMembers: RenameZipMembers, Cleanup: this);

    internal string CleanExtension(string extension) => ApplyCase(extension, ExtensionCase);

    private static string ApplyCase(string value, FilenameCase mode) => mode switch
    {
        FilenameCase.Uppercase => value.ToUpperInvariant(),
        FilenameCase.Lowercase => value.ToLowerInvariant(),
        _ => value
    };

    [GeneratedRegex(" {2,}")]
    private static partial Regex ExtraSpaces();

    // Require whitespace on at least one side so AC-DC and ABC123-01 stay intact.
    [GeneratedRegex(@" +[-–—] *|[-–—] +", RegexOptions.NonBacktracking)]
    private static partial Regex SpacedDash();

    internal string CleanStem(string stem)
    {
        stem = Underscores switch
        {
            UnderscoreReplacement.Space => stem.Replace('_', ' '),
            UnderscoreReplacement.Apostrophe => stem.Replace('_', '\''),
            UnderscoreReplacement.Remove => stem.Replace("_", ""),
            _ => stem
        };
        if (NormalizeSeparators) stem = SpacedDash().Replace(stem, " - ");
        if (CollapseSpaces) stem = ExtraSpaces().Replace(stem, " ");
        if (TrimWhitespace) stem = stem.Trim();
        string track = "";
        if (LeadingTrackId.Parse(stem, allowSuffix: true) is { } id)
        {
            int length = id.Prefix.Length + id.Separator.Length + id.Digits.Length + id.Suffix.Length;
            track = ApplyCase(stem[..length], TrackIdCase);
            stem = stem[length..];
        }
        var culture = CultureInfo.CurrentCulture;
        return track + (LetterCase switch
        {
            TitleCaseMode.Title => culture.TextInfo.ToTitleCase(PreserveUppercase ? stem : stem.ToLower(culture)),
            TitleCaseMode.Uppercase => stem.ToUpper(culture),
            TitleCaseMode.Lowercase => stem.ToLower(culture),
            _ => stem
        });
    }
}
