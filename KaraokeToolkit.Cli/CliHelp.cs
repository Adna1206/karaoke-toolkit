using KaraokeToolkit.Core.Execution;

namespace KaraokeToolkit.Cli;

internal static class CliHelp
{
    internal static string For(string? topic)
    {
        if (topic is null or "run") return CliApplication.Help;
        if (CliOperationCatalog.Get(OperationId.DiscRip).MatchesName(topic))
            return "Usage: karaoke-toolkit rip-cdg --device DEVICE --output FOLDER --disc-name NAME --experimental [--tracks all|1,2,4-6] [--format Bin|AudioG|Zip] [--cdrdao EXECUTABLE] [conversion options] [--dry-run]\nPhysical CD+G capture remains experimental. Uses the existing Core ripper and selected encoding settings.";
        try
        {
            var operation = CliOperationCatalog.Resolve(topic);
            var description = OperationCatalog.Get(operation.OperationId);
            if (operation.OperationId == OperationId.ChangeAudioKey)
                return """
                    Usage: karaoke-toolkit run change-audio-key PATH... --output EXISTING_FOLDER --semitones NUMBER [options]
                    Shifts pitch while preserving tempo. Accepts loose audio, single-track karaoke ZIPs, MP4, AVI and folders.
                    --semitones NUMBER         Whole number from -12 to +12. Zero skips the tracks.
                    --dry-run                 Inspect the planned shift without publishing adjusted copies.
                    Other options: --recurse, --no-recurse, --overwrite fail|skip|replace, --input PATH, --json, --quiet, --report NEW.json|NEW.txt.
                    """;
            if (operation.OperationId == OperationId.NormalizeAudioGain)
                return """
                    Usage: karaoke-toolkit run normalize-audio-gain PATH... --output EXISTING_FOLDER [options]
                    Accepts loose audio, single-track karaoke ZIPs, and folders.
                    Writes gain-adjusted copies and matching CDG companions. The output folder must be outside the sources.
                    --mode loudness|peak|offset (default loudness)
                    --target-lufs NUMBER        Integrated loudness (default -16).
                    --peak-ceiling NUMBER      True-peak ceiling or peak-mode target in dBTP (default -1).
                    --gain-db NUMBER           Signed gain adjustment, required in offset mode.
                    --dry-run                  Measure tracks and preview gain without writing.
                    Other options: --recurse, --no-recurse, --overwrite fail|skip|replace, --input PATH, --json, --quiet, --report NEW.json|NEW.txt.
                    """;
            if (operation.OperationId == OperationId.GroupByTrackId)
                return """
                    Usage: karaoke-toolkit run group-by-track-id PATH... --output FOLDER [options]
                    Supply files and folders. --whole-folders groups selected folders as units.
                    --recurse scans subfolders when grouping files inside folders.
                    Copy is the default. --move requests a same-volume move. Conflicts block the run.
                    Grouping: --trailing-digits N (default 2) --mask x|X|#|s (default x)
                      or --range-size N --range-start N (default 1) --range-separator TEXT (default " - ").
                    Both modes accept --id-separator TEXT (default "-"; use --id-separator= for none).
                    --minimum-id-digits N     Zero-pad group names to at least N digits (0 keeps source width; maximum 9).
                    Trailing digits: --create-parents [--max-parent-levels N (0 means all)] [--keep-single-child-parents].
                    --check-timing before-batch|before-item  More robust waiting-file checks or faster startup (default before-item).
                    Common: --input PATH (repeatable), --dry-run, --json, --quiet, --report NEW.json|NEW.txt.
                    """;
            string specific = operation.OperationId switch
            {
                OperationId.TagKaraoke or OperationId.PreviewTags => "Tagging: --pattern, --fill-empty-only, --preserve-comments, --preserve-other-tags. Use preview-tags before applying metadata.",
                OperationId.KaraokeToVideo => "Video: --video-container, --video-resolution, --video-smoothing, --video-frame-rate, --video-bitrate, --video-audio-bitrate, --video-audio-fallback-only.",
                OperationId.CleanUpFilenames => "Cleanup: --underscores keep|space|apostrophe|remove, --letter-case keep|title|uppercase|lowercase, --track-id-case and --extension-case keep|uppercase|lowercase. Use on|off with --collapse-spaces, --trim-whitespace, --normalize-separators and --preserve-uppercase. Optional --rename-zip-members, --recurse, --no-recurse. Folder runs without cleanup settings use legacy rules.",
                OperationId.ChangeTrackIdSeparator => "Track IDs: --separator-mode add|remove (default add), --rename-zip-members, --zip-algorithm, --zip-level, --recurse, --no-recurse.",
                OperationId.OrganizeFiles => "Alphabetical grouping: --ignore-leading-the, --alphabetical-track-id-separator TEXT|whitespace. Selected folders are scanned recursively.",
                OperationId.OrganizeFolders => "Groups immediate child folders. This operation moves directories; --no-recurse does not change its scope.",
                OperationId.FlattenOneLayer => "Moves entries into selected roots. Use --levels N|all. The default is 1.",
                OperationId.GroupByDiscId => "Disc grouping: --filename-pattern PATTERN, --no-normalize-folders, --normalize-filenames, --uppercase-disc, --no-rename-zip-members, --recurse, --no-recurse, --write-recovery-verification MODE.",
                OperationId.RenameByPattern => "Rename: --source-pattern PATTERN, --destination-pattern PATTERN, --keep-disc-case, --keep-disc-spaces, --rename-zip-members, --recurse, --no-recurse, --write-recovery-verification MODE.",
                OperationId.RestoreQuarantined => "Inputs must be Damaged batch manifest.json files. Existing originals are protected.",
                OperationId.QuarantineInvalid => "Validate first, then move only eligible failures to Damaged with restoration manifests. --dry-run reports candidates without moving them.",
                OperationId.ValidateKaraoke => "Read-only structural, pairing and archive checks. Use quarantine to explicitly move eligible failures.",
                _ => "Conversion: --options, --encoder, --bitrate, --zip-algorithm, --zip-level, --recurse, --no-recurse, --cue-text, --no-cue-text, --validate-inputs. Only applicable settings are used."
            };
            return $"Karaoke Toolkit CLI — {operation.Name}\n{description.Description}\nCore ID: {description.Identifier}\nUsage: karaoke-toolkit run {operation.Name} PATH... [options]\n" +
                (description.RequiresFolders ? "Inputs: folders only.\n" : "Inputs: supported files or folders.\n") + specific +
                "\nCommon: --input PATH (repeatable), --dry-run, --json, --quiet, --report NEW.json|NEW.txt.\n" +
                "Defaults: keep originals, overwrite fail; --overwrite fail|skip|replace.\nMedia conversions support --output EXISTING_FOLDER with originals kept.\n";
        }
        catch (CliUsageException)
        {
            return topic switch
            {
                "recipe" => "Usage: karaoke-toolkit recipe list FOLDER | show FILE | validate FILE | run FILE PATH... [--dry-run] [--json] [--quiet] [--report NEW.json|NEW.txt]\nRecipe steps retain their saved settings and must use fail/skip/replace, never Ask. recover JOURNAL also resumes recipes.",
                "disc-list" => "Usage: karaoke-toolkit disc-list [--cdrdao EXECUTABLE] [--json]\nScan for cdrdao-compatible discs; requires device access. Does not request elevation.",
                "quarantine" => "Usage: karaoke-toolkit quarantine PATH... [--no-recurse] [--dry-run] [--json] [--quiet] [--report NEW.json|NEW.txt]\nValidate inputs and move eligible failures into Damaged with restoration manifests; never moves valid files.",
                "completion" => "Usage: karaoke-toolkit completion powershell|bash|zsh\nPrint shell completion setup; evaluate it in your own shell or save to a profile.",
                "path" => "Usage: karaoke-toolkit path powershell|bash|zsh\nPrint optional PATH setup for this installation. Does not modify profiles or environment itself.",
                "recover" or "recovery-list" or "operations" => CliApplication.Help,
                _ => throw new CliUsageException("Unknown help topic: " + topic)
            };
        }
    }
}
