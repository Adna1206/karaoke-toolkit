using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Audio;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.FileOperations.DiscGrouping;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;
using KaraokeToolkit.Core.Tagging;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Video;
using KaraokeToolkit.Core.Settings;
using KaraokeToolkit.Core.FileOperations.TrackGrouping;
using KaraokeToolkit.Core.Audio.Adjustment;

namespace KaraokeToolkit.Cli;

public sealed class CliUsageException(string message) : Exception(message);

public sealed record CliArguments(string Command, OperationRequest? Request, string[] Inputs, string? Journal, bool Json, bool Quiet, string? ReportPath)
{
    public bool DryRun { get; init; }
    public string? HelpTopic { get; init; }
    internal static readonly string[] GroupingFlags = ["whole-folders", "move", "create-parents", "keep-single-child-parents"];
    internal static readonly string[] GroupingValues = ["trailing-digits", "range-size", "range-start", "id-separator", "minimum-id-digits",
        "range-separator", "mask", "max-parent-levels"];
    private static readonly string[] AudioEditValues = ["mode", "target-lufs", "peak-ceiling", "gain-db", "semitones"];
    private static readonly HashSet<string> Flags = ["json", "quiet", "recurse", "no-recurse", "delete-originals", "keep-originals", "cue-text", "no-cue-text",
        "validate-inputs", "no-validate-inputs", "ignore-leading-the", "no-ignore-leading-the", "fill-empty-only", "preserve-comments", "preserve-other-tags", "video-audio-fallback-only", "dry-run", "batch-resume", "no-batch-resume", "rename-zip-members",
        "no-rename-zip-members", "no-normalize-folders", "normalize-filenames", "uppercase-disc", "keep-disc-case", "keep-disc-spaces"];
    private static readonly string[] CleanupValues = ["underscores", "letter-case", "track-id-case", "extension-case",
        "collapse-spaces", "trim-whitespace", "normalize-separators", "preserve-uppercase"];
    private static readonly HashSet<string> Values = [.. CleanupValues, "input", "options", "overwrite", "encoder", "bitrate", "zip-level", "zip-algorithm", "pattern", "report",
        "video-container", "video-resolution", "video-smoothing", "video-frame-rate", "video-bitrate", "video-audio-bitrate", "output", "recovery-verification", "check-timing", "separator-mode",
        "filename-pattern", "source-pattern", "destination-pattern", "alphabetical-track-id-separator", "levels", "write-recovery-verification"];
    public static CliArguments Parse(string[] args, Func<SharedSettingsSnapshot>? loadProfile = null)
    {
        if (args.Length == 0 || args.TakeWhile(a => a != "--").Any(a => a is "--help" or "-h")) return new("help", null, [], null, false, false, null)
        { HelpTopic = args.Length > 1 && args[0] == "run" && !args[1].StartsWith('-') ? args[1] : args.FirstOrDefault(a => !a.StartsWith('-')) };
        if (args.Length == 1 && args[0] == "--version") return new("version", null, [], null, false, false, null);
        string command = args[0].ToLowerInvariant();
        int start = 1;
        OperationId? operation = null;
        if (command == "run")
        {
            if (args.Length < 2 || args[1].StartsWith('-')) throw new CliUsageException("run requires an operation. Use operations to list choices.");
            string key = args[1]; start = 2;
            var registration = CliOperationCatalog.Resolve(key);
            if (registration.DedicatedCommand) throw new CliUsageException("Use " + registration.Name + " directly; see " + registration.Name + " --help.");
            operation = registration.OperationId;
        }
        else if (command is not ("operations" or "recovery-list" or "recover"))
        {
            var shortcut = CliOperationCatalog.Exposed.SingleOrDefault(registration =>
                registration.OperationId is (OperationId.ValidateKaraoke or OperationId.TagKaraoke or OperationId.PreviewTags) &&
                registration.MatchesName(command));
            operation = shortcut?.OperationId ?? throw new CliUsageException("Unknown command: " + args[0]);
        }

        var inputs = new List<string>();
        var options = new Dictionary<string, string?>(StringComparer.Ordinal);
        bool positional = false;
        for (int i = start; i < args.Length; i++)
        {
            string argument = args[i];
            if (argument == "--" && !positional) { positional = true; continue; }
            if (positional || !argument.StartsWith('-')) { inputs.Add(argument); continue; }
            if (!argument.StartsWith("--")) throw new CliUsageException("Unknown option: " + argument);
            string[] pair = argument[2..].Split('=', 2); string name = pair[0]; string? value = pair.Length == 2 ? pair[1] : null;
            bool isFlag = Flags.Contains(name) || GroupingFlags.Contains(name);
            bool isValue = Values.Contains(name) || GroupingValues.Contains(name) || AudioEditValues.Contains(name);
            if (!isFlag && !isValue) throw new CliUsageException("Unknown option: --" + name);
            if (isFlag && value != null) throw new CliUsageException("--" + name + " is a flag, not a value option.");
            if (isValue && value == null)
            {
                if (++i >= args.Length || args[i].StartsWith("--")) throw new CliUsageException("Missing value for --" + name);
                value = args[i];
            }
            if (isValue && name is not ("id-separator" or "range-separator" or "alphabetical-track-id-separator") && string.IsNullOrWhiteSpace(value))
                throw new CliUsageException("Empty value for --" + name);
            if (name == "input") { inputs.Add(value!); continue; }
            if (!options.TryAdd(name, value)) throw new CliUsageException("Option repeated: --" + name);
        }
        foreach (var (yes, no) in new[] { ("recurse", "no-recurse"), ("delete-originals", "keep-originals"), ("cue-text", "no-cue-text"),
            ("validate-inputs", "no-validate-inputs"), ("ignore-leading-the", "no-ignore-leading-the"), ("batch-resume", "no-batch-resume"),
            ("rename-zip-members", "no-rename-zip-members") })
            if (options.ContainsKey(yes) && options.ContainsKey(no)) throw new CliUsageException($"Cannot combine --{yes} and --{no}.");

        bool json = options.ContainsKey("json"), quiet = options.ContainsKey("quiet");
        string? report = options.GetValueOrDefault("report");
        if (report != null)
        {
            report = Path.GetFullPath(report);
            if (Path.GetExtension(report).ToLowerInvariant() is not (".json" or ".txt")) throw new CliUsageException("Report must have a .json or .txt extension.");
            if (File.Exists(report) || Directory.Exists(report)) throw new CliUsageException("Report already exists; reports are never overwritten: " + report);
            if (!Directory.Exists(Path.GetDirectoryName(report))) throw new CliUsageException("Report directory does not exist.");
            // Fail before processing if another run already owns the report folder.
            // Report publication reacquires it after the operation releases its own folders.
            using var reportFolder = OperationFolderLease.AcquireForFile(report);
        }
        if (operation == null)
        {
            if (options.Keys.Any(k => k is not ("json" or "quiet" or "report")))
                throw new CliUsageException("Processing settings require run, validate-karaoke-files, tag-karaoke-files or preview-tags.");
            if (command == "operations" && inputs.Count > 0) throw new CliUsageException("operations does not take input paths.");
            if (command == "recover" && inputs.Count != 1) throw new CliUsageException("recover requires exactly one journal path from recovery-list.");
            if (command is "operations" or "recovery-list" && report != null) throw new CliUsageException("--report is only available for operation results.");
            return new(command, null, inputs.ToArray(), command == "recover" ? inputs[0] : null, json, quiet, report);
        }
        if (inputs.Count == 0) throw new CliUsageException("At least one input path is required. Use --input PATH or positional paths.");
        ValidateFileToolFlags(operation.Value, options);
        var profile = loadProfile?.Invoke();
        bool move = options.ContainsKey("move");
        var defaults = profile?.ForUnattendedOperation(operation.Value, inputs, move) ?? new OperationRequest(operation.Value, inputs);
        if (operation is OperationId.NormalizeAudioGain or OperationId.ChangeAudioKey)
            return new(command, ParseAudioEdit(options, defaults), inputs.ToArray(), null, json, quiet, report)
            { DryRun = options.ContainsKey("dry-run") };
        if (options.Keys.Any(AudioEditValues.Contains))
            throw new CliUsageException("Audio adjustment settings require normalize-audio-gain or change-audio-key.");
        bool saveResumableRun = options.ContainsKey("batch-resume") || defaults.SaveResumableRun && !options.ContainsKey("no-batch-resume");
        var recoveryVerification = options.TryGetValue("recovery-verification", out string? verification)
            ? ParseRecoveryVerification(verification!, "recovery-verification")
            : profile == null ? OperationCapabilities.DefaultRecoveryVerification(operation.Value, move) : defaults.RecoveryVerification;
        var checkTiming = options.GetValueOrDefault("check-timing") switch
        {
            null => defaults.CheckTiming,
            "before-batch" => FileCheckTiming.BeforeBatch,
            "before-item" => FileCheckTiming.BeforeItem,
            _ => throw new CliUsageException("--check-timing expects before-batch or before-item.")
        };
        if (options.ContainsKey("recovery-verification") && !OperationCapabilities.SupportsRecoveryVerification(operation.Value))
            throw new CliUsageException("Recovery verification overrides require a media conversion, file move, grouping copy or tagging operation.");
        if (options.ContainsKey("check-timing") && !OperationCapabilities.SupportsFileCheckTiming(operation.Value))
            throw new CliUsageException("File check timing overrides require a media conversion or file move operation.");
        if ((options.ContainsKey("batch-resume") || options.ContainsKey("no-batch-resume")) &&
            !OperationCapabilities.SupportsBatchContinuation(operation.Value))
            throw new CliUsageException("This operation does not support a batch continuation override.");
        if (operation == OperationId.GroupByTrackId)
            return new(command, ParseGrouping(options, inputs) with
            { RecoveryVerification = recoveryVerification, SaveResumableRun = saveResumableRun, CheckTiming = checkTiming }, inputs.ToArray(), null, json, quiet, report)
            { DryRun = options.ContainsKey("dry-run") };
        if (options.Keys.Any(k => GroupingFlags.Contains(k) || GroupingValues.Contains(k)))
            throw new CliUsageException("Track grouping settings require run group-by-track-id.");

        var processing = LoadOptions(options.GetValueOrDefault("options"), defaults.Options, out bool explicitBitrate);
        if (options.ContainsKey("recurse")) processing = processing with { RecurseFolders = true };
        if (options.ContainsKey("no-recurse")) processing = processing with { RecurseFolders = false };
        if (options.ContainsKey("delete-originals")) processing = processing with { DeleteOldFiles = true };
        if (options.ContainsKey("keep-originals")) processing = processing with { DeleteOldFiles = false };
        if (options.ContainsKey("cue-text")) processing = processing with { AutoCreateCueText = true };
        if (options.ContainsKey("no-cue-text")) processing = processing with { AutoCreateCueText = false };
        if (options.TryGetValue("encoder", out string? encoder)) processing = processing with { AudioEncoder = EnumValue<AudioEncoder>(encoder!) };
        if (!explicitBitrate && profile != null)
            processing = processing with
            {
                AudioBitrate = profile.BitrateFor(operation is OperationId.LosslessGToMp3G or OperationId.KmaToMp3G ? AudioEncoder.MP3 : processing.AudioEncoder, processing.AudioBitrate)
            };
        if (options.TryGetValue("bitrate", out string? bitrate)) processing = processing with { AudioBitrate = Number(bitrate!, "bitrate") };
        if (options.TryGetValue("zip-level", out string? level)) processing = processing with { ZipCompression = ZipCompressionMigration.FromLegacy(Number(level!, "zip-level")) };
        if (options.TryGetValue("zip-algorithm", out string? algorithm)) processing = processing with { ZipAlgorithm = EnumValue<ZipAlgorithm>(algorithm!) };
        if (options.TryGetValue("separator-mode", out string? separator))
            processing = processing with { TrackIdSeparator = EnumValue<TrackIdSeparatorMode>(separator!) };
        if (operation == OperationId.CleanUpFilenames &&
            options.Keys.Any(key => CleanupValues.Contains(key) || key is "rename-zip-members" or "no-rename-zip-members"))
            processing = processing with { FilenameCleanup = CleanupSettings(processing.FilenameCleanup ?? new(), options) };
        if (operation == OperationId.ChangeTrackIdSeparator &&
            (options.ContainsKey("rename-zip-members") || options.ContainsKey("no-rename-zip-members")))
            processing = processing with { RenameTrackIdZipMembers = options.ContainsKey("rename-zip-members") };
        if (options.TryGetValue("video-container", out string? container)) processing = processing with { VideoContainer = EnumValue<VideoContainer>(container!) };
        if (options.TryGetValue("video-resolution", out string? resolution)) processing = processing with { VideoResolution = EnumValue<VideoResolution>(resolution!) };
        if (options.TryGetValue("video-smoothing", out string? smoothing)) processing = processing with { VideoGraphicsSmoothing = EnumValue<VideoGraphicsSmoothing>(smoothing!) };
        if (options.TryGetValue("video-frame-rate", out string? fps)) processing = processing with { VideoFrameRate = Number(fps!, "video-frame-rate") };
        if (options.TryGetValue("video-bitrate", out string? videoRate)) processing = processing with { VideoBitrateKbps = Number(videoRate!, "video-bitrate") };
        if (options.TryGetValue("video-audio-bitrate", out string? audioRate)) processing = processing with { VideoAudioBitrateKbps = Number(audioRate!, "video-audio-bitrate") };
        if (options.ContainsKey("video-audio-fallback-only")) processing = processing with { VideoAudioMatchSourceBitrate = false };
        var overwrite = options.TryGetValue("overwrite", out string? policy) ? EnumValue<OverwritePolicy>(policy!) : defaults.OverwritePolicy;
        if (overwrite == OverwritePolicy.Ask) throw new CliUsageException("--overwrite must be fail, skip or replace; the CLI never prompts.");
        string pattern = options.GetValueOrDefault("pattern") ?? defaults.TaggingPattern;
        bool tagging = operation is OperationId.TagKaraoke or OperationId.PreviewTags;
        if (!tagging && options.Keys.Any(k => k is "pattern" or "fill-empty-only" or "preserve-comments" or "preserve-other-tags"))
            throw new CliUsageException("Tag settings require tag-karaoke-files or preview-tags.");
        if (operation != OperationId.KaraokeToVideo && options.Keys.Any(k => k.StartsWith("video-", StringComparison.Ordinal)))
            throw new CliUsageException("Video settings require run karaoke-to-video.");
        if (operation != OperationId.OrganizeFiles && (options.ContainsKey("ignore-leading-the") || options.ContainsKey("no-ignore-leading-the")))
            throw new CliUsageException("--ignore-leading-the requires run group-by-alphabet-files.");
        if (tagging) _ = new FilenameTagPattern(pattern);
        var capability = OperationCatalog.Get(operation.Value);
        string outputFolder = options.TryGetValue("output", out var destination) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination!)) : "";
        if (outputFolder.Length > 0 && (!capability.IsConversion ||
            OperationCapabilities.RenamesFilenames(capability.Id) || capability.Id == OperationId.CreateCueAndTextFiles))
            throw new CliUsageException("--output is available for media conversions only.");
        new ConversionRequest(capability.IsConversion ? capability.Id : OperationId.AudioGToZip, ".", processing) { OutputFolder = outputFolder }.Validate();
        var request = new OperationRequest(operation.Value, inputs.ToArray())
        {
            RecoveryVerification = recoveryVerification, SaveResumableRun = saveResumableRun, CheckTiming = checkTiming,
            Options = processing, OverwritePolicy = overwrite,
            ValidateBeforeConversion = !options.ContainsKey("no-validate-inputs") && (options.ContainsKey("validate-inputs") || defaults.ValidateBeforeConversion),
            OutputFolder = outputFolder,
            IgnoreLeadingThe = !options.ContainsKey("no-ignore-leading-the") && (options.ContainsKey("ignore-leading-the") || defaults.IgnoreLeadingThe), TaggingPattern = pattern,
            Tagging = new(options.ContainsKey("fill-empty-only"), !options.ContainsKey("preserve-comments"), !options.ContainsKey("preserve-other-tags"))
        };
        return new(command, WithFileToolOptions(request, defaults, options), inputs.ToArray(), null, json, quiet, report)
        { DryRun = options.ContainsKey("dry-run") };
    }

    private static FilenameCleanupOptions CleanupSettings(FilenameCleanupOptions defaults, IReadOnlyDictionary<string, string?> options)
    {
        T Choice<T>(string name, T fallback) where T : struct, Enum =>
            options.TryGetValue(name, out var value) ? EnumValue<T>(value!) : fallback;
        bool Toggle(string name, bool fallback) => options.GetValueOrDefault(name) switch
        {
            null => fallback, "on" => true, "off" => false,
            _ => throw new CliUsageException($"--{name} requires on or off.")
        };
        return defaults with
        {
            Underscores = Choice("underscores", defaults.Underscores),
            LetterCase = Choice("letter-case", defaults.LetterCase),
            TrackIdCase = Choice("track-id-case", defaults.TrackIdCase),
            ExtensionCase = Choice("extension-case", defaults.ExtensionCase),
            CollapseSpaces = Toggle("collapse-spaces", defaults.CollapseSpaces),
            TrimWhitespace = Toggle("trim-whitespace", defaults.TrimWhitespace),
            NormalizeSeparators = Toggle("normalize-separators", defaults.NormalizeSeparators),
            PreserveUppercase = Toggle("preserve-uppercase", defaults.PreserveUppercase),
            RenameZipMembers = options.ContainsKey("rename-zip-members") ||
                defaults.RenameZipMembers && !options.ContainsKey("no-rename-zip-members")
        };
    }

    private static void ValidateFileToolFlags(OperationId operation, IReadOnlyDictionary<string, string?> options)
    {
        foreach (string name in options.Keys)
        {
            bool applies = name switch
            {
                _ when CleanupValues.Contains(name) => operation == OperationId.CleanUpFilenames,
                "separator-mode" => operation == OperationId.ChangeTrackIdSeparator,
                "rename-zip-members" or "no-rename-zip-members" => operation is
                    OperationId.ChangeTrackIdSeparator or OperationId.CleanUpFilenames or OperationId.GroupByDiscId or OperationId.RenameByPattern,
                "filename-pattern" or "no-normalize-folders" or "normalize-filenames" or "uppercase-disc" => operation == OperationId.GroupByDiscId,
                "source-pattern" or "destination-pattern" or "keep-disc-case" or "keep-disc-spaces" => operation == OperationId.RenameByPattern,
                "write-recovery-verification" => operation is OperationId.GroupByDiscId or OperationId.RenameByPattern,
                "alphabetical-track-id-separator" => operation == OperationId.OrganizeFiles,
                "levels" => operation == OperationId.FlattenOneLayer,
                _ => true
            };
            if (!applies) throw new CliUsageException($"--{name} does not apply to {OperationCommandNames.Get(operation)}.");
        }
    }

    private static OperationRequest WithFileToolOptions(OperationRequest request, OperationRequest defaults,
        IReadOnlyDictionary<string, string?> options)
    {
        if (request.OperationId == OperationId.GroupByDiscId)
            request = request with
            {
                DiscGrouping = new DiscGroupingOptions(!options.ContainsKey("no-normalize-folders"),
                    options.ContainsKey("normalize-filenames"), options.GetValueOrDefault("filename-pattern"),
                    options.ContainsKey("uppercase-disc"), !options.ContainsKey("no-rename-zip-members"))
            };
        if (request.OperationId == OperationId.RenameByPattern)
        {
            var rename = new FilenameRenameOptions();
            request = request with
            {
                FilenameRename = rename with
                {
                    SourcePattern = options.GetValueOrDefault("source-pattern") ?? rename.SourcePattern,
                    DestinationPattern = options.GetValueOrDefault("destination-pattern") ?? rename.DestinationPattern,
                    UppercaseDisc = !options.ContainsKey("keep-disc-case"),
                    RemoveDiscWhitespace = !options.ContainsKey("keep-disc-spaces"),
                    RenameZipMembers = options.ContainsKey("rename-zip-members")
                }
            };
        }
        if (options.TryGetValue("levels", out string? levels))
        {
            if (levels == "all") request = request with { FlattenLevels = 0 };
            else if (int.TryParse(levels, NumberStyles.None, CultureInfo.InvariantCulture, out int depth) && depth > 0)
                request = request with { FlattenLevels = depth };
            else throw new CliUsageException("--levels expects a positive integer or all.");
        }
        if (options.TryGetValue("alphabetical-track-id-separator", out string? separator))
        {
            if (string.IsNullOrEmpty(separator)) throw new CliUsageException("Enter a Track ID separator or use whitespace.");
            request = request with { AlphabeticalTrackIdSeparator = separator == "whitespace" ? " " : separator };
        }
        return request with
        {
            WriteRecoveryVerification = options.TryGetValue("write-recovery-verification", out string? verification)
                ? ParseRecoveryVerification(verification!, "write-recovery-verification") : defaults.WriteRecoveryVerification
        };
    }

    private static RecoveryVerificationMode ParseRecoveryVerification(string value, string name) => value switch
    {
        "sha256" => RecoveryVerificationMode.Sha256,
        "xxhash128" => RecoveryVerificationMode.XxHash128,
        "metadata" => RecoveryVerificationMode.MetadataOnly,
        "none" => RecoveryVerificationMode.None,
        _ => throw new CliUsageException($"--{name} expects sha256, xxhash128, metadata or none.")
    };

    private static OperationRequest ParseAudioEdit(Dictionary<string, string?> options, OperationRequest defaults)
    {
        bool key = defaults.OperationId == OperationId.ChangeAudioKey;
        string operation = OperationCommandNames.Get(defaults.OperationId);
        foreach (string name in options.Keys)
            if (name is not ("json" or "quiet" or "report" or "dry-run" or "output" or "recurse" or "no-recurse" or "overwrite") &&
                !(key ? name == "semitones" : AudioEditValues.Contains(name) && name != "semitones"))
                throw new CliUsageException($"--{name} does not apply to {operation}.");
        string output = options.GetValueOrDefault("output") ?? throw new CliUsageException($"{operation} requires --output FOLDER.");
        var request = defaults with
        {
            OutputFolder = Path.GetFullPath(output),
            OverwritePolicy = options.GetValueOrDefault("overwrite") switch
            {
                null or "fail" => OverwritePolicy.Fail,
                "skip" => OverwritePolicy.Skip,
                "replace" => OverwritePolicy.Replace,
                _ => throw new CliUsageException("--overwrite expects fail, skip or replace.")
            },
            Options = defaults.Options with
            {
                RecurseFolders = options.ContainsKey("recurse") || defaults.Options.RecurseFolders && !options.ContainsKey("no-recurse")
            }
        };
        if (key)
        {
            if (!int.TryParse(options.GetValueOrDefault("semitones"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int semitones))
                throw new CliUsageException("Use --semitones with a signed whole number.");
            var audioKey = new AudioKeyOptions { Semitones = semitones };
            audioKey.Validate();
            return request with { AudioKey = audioKey };
        }
        var mode = options.GetValueOrDefault("mode") switch
        {
            null or "loudness" => AudioGainMode.Loudness,
            "peak" => AudioGainMode.Peak,
            "offset" => AudioGainMode.Offset,
            _ => throw new CliUsageException("--mode expects loudness, peak or offset.")
        };
        if (options.ContainsKey("gain-db") != (mode == AudioGainMode.Offset))
            throw new CliUsageException("Use --gain-db with --mode offset.");
        if (options.ContainsKey("target-lufs") && mode != AudioGainMode.Loudness)
            throw new CliUsageException("--target-lufs requires loudness mode.");
        double Read(string name, double fallback)
        {
            string? value = options.GetValueOrDefault(name);
            if (value == null) return fallback;
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number))
                return number;
            throw new CliUsageException($"--{name} expects a number.");
        }
        var gain = new AudioGainOptions();
        gain = gain with { Mode = mode, TargetLufs = Read("target-lufs", gain.TargetLufs),
            PeakCeilingDbtp = Read("peak-ceiling", gain.PeakCeilingDbtp), OffsetDb = Read("gain-db", gain.OffsetDb) };
        gain.Validate();
        return request with { AudioGain = gain };
    }

    private static OperationRequest ParseGrouping(Dictionary<string, string?> options, List<string> inputs)
    {
        foreach (string name in options.Keys)
            if (name is not ("json" or "quiet" or "report" or "dry-run" or "output" or "recurse" or "no-recurse" or "recovery-verification" or "check-timing" or "batch-resume" or "no-batch-resume")
                && !GroupingFlags.Contains(name) && !GroupingValues.Contains(name))
                throw new CliUsageException($"--{name} is unavailable for group-by-track-id.");

        var output = options.GetValueOrDefault("output") ?? throw new CliUsageException("group-by-track-id requires --output FOLDER.");
        var defaults = new TrackGroupingOptions();
        int Setting(string name, int fallback) => options.TryGetValue(name, out var value) ? Number(value!, name) : fallback;
        int rangeSize = Setting("range-size", defaults.RangeSize);
        if (options.ContainsKey("range-size") && rangeSize == 0)
            throw new CliUsageException("--range-size must be positive.");
        if (rangeSize > 0 && options.Keys.Any(k => k is "trailing-digits" or "mask" or "create-parents" or "max-parent-levels" or "keep-single-child-parents"))
            throw new CliUsageException("Trailing-digit settings cannot be combined with --range-size.");
        if (rangeSize == 0 && options.Keys.Any(k => k is "range-start" or "range-separator"))
            throw new CliUsageException("--range-start and --range-separator require --range-size.");
        if (!options.ContainsKey("create-parents") && options.Keys.Any(k => k is "max-parent-levels" or "keep-single-child-parents"))
            throw new CliUsageException("Parent settings require --create-parents.");
        if (options.ContainsKey("whole-folders") && options.ContainsKey("recurse"))
            throw new CliUsageException("--recurse scans folder contents and cannot be combined with --whole-folders.");

        return new(OperationId.GroupByTrackId, inputs.ToArray())
        {
            OutputFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output)),
            Grouping = defaults with
            {
                WholeFolders = options.ContainsKey("whole-folders"),
                Recurse = options.ContainsKey("recurse"),
                Move = options.ContainsKey("move"),
                CreateParents = options.ContainsKey("create-parents"),
                SkipSingleChildParents = !options.ContainsKey("keep-single-child-parents"),
                TrailingDigits = Setting("trailing-digits", defaults.TrailingDigits),
                RangeSize = rangeSize,
                RangeStart = Setting("range-start", defaults.RangeStart),
                MaxParentLevels = Setting("max-parent-levels", defaults.MaxParentLevels),
                MinimumIdDigits = Setting("minimum-id-digits", defaults.MinimumIdDigits),
                IdSeparator = options.GetValueOrDefault("id-separator") ?? defaults.IdSeparator,
                RangeSeparator = options.GetValueOrDefault("range-separator") ?? defaults.RangeSeparator,
                Mask = options.GetValueOrDefault("mask") ?? defaults.Mask
            }
        };
    }

    private static int Number(string text, string name) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
        ? number : throw new CliUsageException("--" + name + " requires a nonnegative whole number.");
    private static T EnumValue<T>(string text) where T : struct, Enum => Enum.TryParse<T>(text, true, out var value) && Enum.IsDefined(value) && !int.TryParse(text, out _)
        ? value : throw new CliUsageException($"Invalid {typeof(T).Name}: {text}. Choose {string.Join(", ", Enum.GetNames<T>())}.");

    private static ConversionOptions LoadOptions(string? file, ConversionOptions defaults, out bool explicitBitrate)
    {
        explicitBitrate = false;
        if (file == null) return defaults;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("Expected an options object.");
            var names = typeof(ConversionOptions).GetProperties().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
                if (!names.Contains(property.Name) || !seen.Add(property.Name)) throw new JsonException("Unknown or repeated setting: " + property.Name);
            var settings = new JsonSerializerOptions(); settings.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
            var normalized = JsonSerializer.SerializeToNode(defaults, settings)!.AsObject();
            foreach (var field in document.RootElement.EnumerateObject())
                normalized[field.Name] = JsonNode.Parse(field.Value.GetRawText());
            // Core's persisted-data converter supports historical ZIP presets. CLI
            // settings use today's levels, accepting numbers, numeric strings or names.
            if (document.RootElement.TryGetProperty(nameof(ConversionOptions.ZipCompression), out var compression))
            {
                string text = compression.ValueKind == JsonValueKind.Number ? compression.GetInt32().ToString(CultureInfo.InvariantCulture) : compression.GetString()!;
                int level = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : (int)EnumValue<ZipCompression>(text);
                normalized[nameof(ConversionOptions.ZipCompression)] = ((int)ZipCompressionMigration.FromLegacy(level)).ToString(CultureInfo.InvariantCulture);
            }
            explicitBitrate = document.RootElement.TryGetProperty(nameof(ConversionOptions.AudioBitrate), out _);
            return normalized.Deserialize<ConversionOptions>(settings)!;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or FormatException or NotSupportedException or System.Reflection.TargetInvocationException)
        { throw new CliUsageException("Cannot load --options: " + error.Message); }
    }
}
