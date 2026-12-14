using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;

namespace KaraokeToolkit.App.Features.FilenameRename;

public sealed partial class CleanupSettingsViewModel(FilenameCleanupOptions initial) : ObservableObject
{
    public string[] Replacements { get; } = ["Keep", "Space", "Apostrophe", "Remove"];
    public string[] LetterCases { get; } = ["Keep original", "Title case", "Uppercase", "Lowercase"];
    public string[] Cases { get; } = ["Keep original", "Uppercase", "Lowercase"];

    [ObservableProperty] public partial int Underscores { get; set; } = (int)initial.Underscores;
    [ObservableProperty] public partial int LetterCase { get; set; } = (int)initial.LetterCase;
    [ObservableProperty] public partial int TrackIdCase { get; set; } = (int)initial.TrackIdCase;
    [ObservableProperty] public partial int ExtensionCase { get; set; } = (int)initial.ExtensionCase;
    [ObservableProperty] public partial bool CollapseSpaces { get; set; } = initial.CollapseSpaces;
    [ObservableProperty] public partial bool TrimWhitespace { get; set; } = initial.TrimWhitespace;
    [ObservableProperty] public partial bool NormalizeSeparators { get; set; } = initial.NormalizeSeparators;
    [ObservableProperty] public partial bool PreserveUppercase { get; set; } = initial.PreserveUppercase;
    [ObservableProperty] public partial bool RenameZipMembers { get; set; } = initial.RenameZipMembers;

    public FilenameCleanupOptions Options => new()
    {
        Underscores = (UnderscoreReplacement)Underscores,
        LetterCase = (TitleCaseMode)LetterCase,
        TrackIdCase = (FilenameCase)TrackIdCase,
        ExtensionCase = (FilenameCase)ExtensionCase,
        CollapseSpaces = CollapseSpaces,
        TrimWhitespace = TrimWhitespace,
        NormalizeSeparators = NormalizeSeparators,
        PreserveUppercase = PreserveUppercase,
        RenameZipMembers = RenameZipMembers
    };

    [RelayCommand]
    private void Reset()
    {
        var defaults = new FilenameCleanupOptions();
        Underscores = (int)defaults.Underscores;
        LetterCase = (int)defaults.LetterCase;
        TrackIdCase = (int)defaults.TrackIdCase;
        ExtensionCase = (int)defaults.ExtensionCase;
        CollapseSpaces = defaults.CollapseSpaces;
        TrimWhitespace = defaults.TrimWhitespace;
        NormalizeSeparators = defaults.NormalizeSeparators;
        PreserveUppercase = defaults.PreserveUppercase;
        RenameZipMembers = defaults.RenameZipMembers;
    }
}
