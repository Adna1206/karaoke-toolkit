using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.FileOperations.Flattening;
using Action = KaraokeToolkit.Core.Execution.OperationId;
using KaraokeToolkit.Core.FileOperations.AlphabeticalGrouping;

namespace KaraokeToolkit.App.Metadata;

public enum OperationInputKind { None, FilesAndFolders, Folders, SingleManifest, SingleDisc }

/// <summary>Immutable UI metadata and routing for one operation. Core remains responsible for format validation.</summary>
public sealed record OperationDefinition(string Id, Action? Action, string Label, string ShortDescription,
    string Description, OperationSection Section, OperationInputKind Inputs, bool Available)
{
    public OperationDefinition(OperationId operation, Action? action, string label, string shortDescription,
        string description, OperationSection section, OperationInputKind inputs, bool available)
        : this(OperationCatalog.Get(operation).Identifier, action, label, shortDescription, description, section, inputs, available) { }

    // Saved favourite IDs remain strings; dynamic saved recipes use Recipe:<GUID>.
    public OperationId? Operation => Section == OperationSection.Recipes ? null : OperationCatalog.Get(Id).Id;
    public bool AllowsMultipleSources => Inputs is OperationInputKind.FilesAndFolders or OperationInputKind.Folders;
    public bool IsRip => Inputs == OperationInputKind.SingleDisc;
    public bool IsRestore => Inputs == OperationInputKind.SingleManifest;
    public bool IsTagging { get; init; }
    public bool IsTrackGrouping => Operation == OperationId.GroupByTrackId;
    public bool IsDiscGrouping => Operation == OperationId.GroupByDiscId;
    public bool IsAudioGain => Operation == OperationId.NormalizeAudioGain;
    public bool IsAudioKey => Operation == OperationId.ChangeAudioKey;
    public bool IsAudioTempo => Operation == OperationId.ChangeAudioTempo;
    public bool IsFilenameRename => Operation is OperationId.RenameByPattern or OperationId.CleanUpFilenames;
    public bool IsTrackIdSeparator => Operation == OperationId.ChangeTrackIdSeparator;
    // The Core allowlist is authoritative for both the builder and imported recipes.
    public bool CanUseInRecipes => KaraokeToolkit.Core.Recipes.RecipeOperations.Supports(Id);
    public AlphabeticalOrganizeScope? OrganizeMode { get; init; }
    public FolderFlattenScope? FlattenScope { get; init; }
    public bool IsValidation => Section != OperationSection.Recipes && Action == null && !IsRip && !IsRestore && !IsTagging &&
        !IsTrackGrouping && !IsDiscGrouping && !IsAudioGain && !IsAudioKey && !IsAudioTempo && !IsFilenameRename &&
        OrganizeMode == null && FlattenScope == null;
}

public sealed class OperationSection
{
    private OperationSection(string header, string icon, string? groupHeading = null)
        => (Header, Icon, GroupHeading) = (header, icon, groupHeading);

    public string Header { get; }
    public string Icon { get; }
    public string? GroupHeading { get; }

    public static OperationSection Favourites { get; } = new("Favourites",
        "M12,2 L15,8.5 L22,9.5 L17,14.5 L18,22 L12,18.5 L6,22 L7,14.5 L2,9.5 L9,8.5 Z", "QUICK ACCESS");
    public static OperationSection KaraokeConversion { get; } = new("Karaoke Conversion",
        "M2,7 H22 L17,2 M22,7 L17,12 M22,17 H2 L7,12 M2,17 L7,22", "PROCESSING");
    public static OperationSection Archives { get; } = new("Archive Tools",
        "M2,3 H22 V8 H2 Z M4,8 V21 H20 V8 M9,12 H15");
    public static OperationSection AudioTools { get; } = new("Audio Tools",
        "M2,10 V14 M7,6 V18 M12,2 V22 M17,5 V19 M22,9 V15");
    public static OperationSection NamesAndTags { get; } = new("Names & Tags",
        "M2,13 L13,2 H22 V11 L11,22 Z M16,7 A1,1 0 1 0 18,7 A1,1 0 1 0 16,7", "LIBRARY");
    public static OperationSection Organization { get; } = new("Organization",
        "M2,2 H11 V8 H2 Z M13,16 H22 V22 H13 Z M6,8 V19 H13 M11,5 H18 V12");
    public static OperationSection ValidationAndReports { get; } = new("Validation & Reports",
        "M8,4 H4 V22 H20 V4 H16 M8,2 H16 V6 H8 Z M8,13 L11,16 L16,10");
    public static OperationSection Recipes { get; } = new("Recipes",
        "M9,2 H15 V8 H9 Z M2,16 H8 V22 H2 Z M16,16 H22 V22 H16 Z M12,8 V12 M5,16 V12 H19 V16");
    public static OperationSection DiscRipping { get; } = new("Disc Ripping",
        "M2,12 A10,10 0 1 0 22,12 A10,10 0 1 0 2,12 M10,12 A2,2 0 1 0 14,12 A2,2 0 1 0 10,12");
}
