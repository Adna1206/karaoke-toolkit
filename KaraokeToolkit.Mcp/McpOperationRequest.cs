using System.ComponentModel;
using System.Text.Json;
using KaraokeToolkit.Core.Audio;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.FileOperations.DiscGrouping;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Settings;
using KaraokeToolkit.Core.Tagging;
using KaraokeToolkit.Core.FileOperations.TrackGrouping;
using KaraokeToolkit.Core.Audio.Adjustment;

namespace KaraokeToolkit.Mcp;

/// <summary>Keeps omitted request fields distinct from explicit values until the profile is resolved.</summary>
public sealed record McpOperationRequest
{
    [Description("Use the name returned by get_operations, such as group-by-alphabet-files.")]
    public required OperationId OperationId { get; init; }
    public required IReadOnlyList<string> Inputs { get; init; }
    [Description("Processing options. For clean-up-filenames, filenameCleanup accepts underscores, letterCase, trackIdCase, extensionCase, collapseSpaces, trimWhitespace, normalizeSeparators, preserveUppercase and renameZipMembers.")]
    public JsonElement? Options { get; init; }
    public OverwritePolicy? OverwritePolicy { get; init; }
    public bool? ValidateBeforeConversion { get; init; }
    public bool? IgnoreLeadingThe { get; init; }
    [Description("group-by-alphabet-files: skip a leading Track ID followed by this separator. A space matches spaces or tabs.")]
    public string? AlphabeticalTrackIdSeparator { get; init; }
    [Description("Flatten depth. Use a positive number of levels or 0 for all. flatten-folders defaults to 1.")]
    public int? FlattenLevels { get; init; }
    [Description("group-by-disc-id options for filename pattern, folder and filename normalization, uppercasing and ZIP members.")]
    public DiscGroupingOptions? DiscGrouping { get; init; }
    [Description("rename-by-filename-pattern options for source and destination patterns, Disc ID formatting and ZIP members.")]
    public FilenameRenameOptions? FilenameRename { get; init; }
    public string? TaggingPattern { get; init; }
    public TaggingOptions? Tagging { get; init; }
    public bool? SaveResumableRun { get; init; }
    public RecoveryVerificationMode? RecoveryVerification { get; init; }
    [Description("ZIP write verification for group-by-disc-id and rename-by-filename-pattern.")]
    public RecoveryVerificationMode? WriteRecoveryVerification { get; init; }
    public FileCheckTiming? CheckTiming { get; init; }
    public TrackGroupingOptions? Grouping { get; init; }
    [Description("normalize-audio-gain settings. Mode is Loudness, Peak or Offset. TargetLufs defaults to -16 and PeakCeilingDbtp defaults to -1.")]
    public AudioGainOptions? AudioGain { get; init; }
    [Description("change-audio-key settings. Use signed whole Semitones from -12 to +12.")]
    public AudioKeyOptions? AudioKey { get; init; }
    public string? OutputFolder { get; init; }

    internal OperationRequest Resolve(SharedSettingsSnapshot profile)
    {
        var request = profile.ForUnattendedOperation(OperationId, Inputs, Grouping?.Move ?? false);
        if (AudioGain != null && OperationId != OperationId.NormalizeAudioGain)
            throw new ArgumentException("AudioGain settings require normalize-audio-gain.");
        if (AudioKey != null && OperationId != OperationId.ChangeAudioKey)
            throw new ArgumentException("AudioKey settings require change-audio-key.");
        var processing = Options is { } explicitOptions
            ? McpConversionOptionsConverter.ReadOptions(explicitOptions, request.Options, Program.JsonOptions)
            : request.Options;
        if (Options is not { } supplied || !supplied.EnumerateObject()
            .Any(property => property.Name.Equals(nameof(ConversionOptions.AudioBitrate), StringComparison.OrdinalIgnoreCase)))
        {
            var encoder = OperationId is OperationId.LosslessGToMp3G or OperationId.KmaToMp3G ? AudioEncoder.MP3 : processing.AudioEncoder;
            processing = processing with { AudioBitrate = profile.BitrateFor(encoder, processing.AudioBitrate) };
        }
        return request with
        {
            Options = processing,
            Grouping = Grouping ?? request.Grouping,
            AudioGain = AudioGain ?? request.AudioGain,
            AudioKey = AudioKey,
            OverwritePolicy = OverwritePolicy ?? request.OverwritePolicy,
            ValidateBeforeConversion = ValidateBeforeConversion ?? request.ValidateBeforeConversion,
            IgnoreLeadingThe = IgnoreLeadingThe ?? request.IgnoreLeadingThe,
            AlphabeticalTrackIdSeparator = AlphabeticalTrackIdSeparator,
            FlattenLevels = FlattenLevels,
            DiscGrouping = DiscGrouping,
            FilenameRename = FilenameRename,
            TaggingPattern = TaggingPattern ?? request.TaggingPattern,
            Tagging = Tagging ?? request.Tagging,
            RecoveryVerification = RecoveryVerification ?? request.RecoveryVerification,
            WriteRecoveryVerification = WriteRecoveryVerification ?? request.WriteRecoveryVerification,
            CheckTiming = CheckTiming ?? request.CheckTiming,
            SaveResumableRun = SaveResumableRun ?? request.SaveResumableRun,
            OutputFolder = OutputFolder ?? request.OutputFolder
        };
    }
}
