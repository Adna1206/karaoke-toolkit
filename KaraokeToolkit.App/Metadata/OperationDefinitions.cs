using KaraokeToolkit.Core.Execution;
using System;
using System.Collections.Generic;
using System.Linq;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.FileOperations.Flattening;
using Action = KaraokeToolkit.Core.Execution.OperationId;
using KaraokeToolkit.Core.FileOperations.AlphabeticalGrouping;

namespace KaraokeToolkit.App.Metadata;

/// <summary>Presentation order and definitions, shared by the operation panel and favourites.</summary>
public static class OperationDefinitions
{
    public static IReadOnlyList<OperationDefinition> All { get; } = Array.AsReadOnly<OperationDefinition>([
        new(OperationId.ZipToBin, Action.ZipToBin, "Convert ZIP to BIN",
            "Create BIN tracks from karaoke ZIPs.",
            "Combine the audio and graphics in each karaoke ZIP into one BIN track.",
            OperationSection.KaraokeConversion, OperationInputKind.FilesAndFolders, true),
        new(OperationId.AudioGToBin, Action.AudioGToBin, "Convert Audio+G to BIN",
            "Combine audio and CDG files into BIN tracks.",
            "Create one BIN track for each matching audio and CDG pair.",
            OperationSection.KaraokeConversion, OperationInputKind.FilesAndFolders, true),
        new(OperationId.BinToZip, Action.BinToZip, "Convert BIN to ZIP",
            "Pack BIN tracks into karaoke ZIPs.",
            "Put the audio and CDG graphics from each BIN track into a ZIP.",
            OperationSection.KaraokeConversion, OperationInputKind.FilesAndFolders, true),
        new(OperationId.AudioGToZip, Action.AudioGToZip, "Convert Audio+G to ZIP",
            "Zip matching audio and CDG files.",
            "Put each matching audio and CDG pair into its own ZIP.",
            OperationSection.KaraokeConversion, OperationInputKind.FilesAndFolders, true),
        new(OperationId.ZipToAudioG, Action.ZipToAudioG, "Convert ZIP to Audio+G",
            "Unzip karaoke audio and graphics.",
            "Extract the audio and CDG files beside each ZIP. Settings controls what happens if files already exist.",
            OperationSection.KaraokeConversion, OperationInputKind.FilesAndFolders, true),
        new(OperationId.BinToAudioG, Action.BinToAudioG, "Convert BIN to Audio+G",
            "Split BIN tracks into audio and CDG files.",
            "Extract the CDG graphics and save the audio in your chosen format.",
            OperationSection.KaraokeConversion, OperationInputKind.FilesAndFolders, true),
        new(OperationId.RepackZip, Action.RepackZip, "Repack ZIP for Compatibility",
            "Recompress ZIPs for older karaoke players.",
            "Rebuild ZIPs with your compression settings and keep all contents. Deflate works best with older players. Delete Originals replaces the ZIP. Otherwise, a separate '(repacked).zip' is created. Use unencrypted, single-part ZIPs.",
            OperationSection.Archives, OperationInputKind.FilesAndFolders, true),
        new(OperationId.ArchiveToZip, Action.ArchiveToZip, "Convert Archive to ZIP",
            "Convert archives such as 7z and RAR to ZIP.",
            "Convert archives such as 7z and RAR to ZIP, keeping their files and folders. Use unencrypted, single-part archives.",
            OperationSection.Archives, OperationInputKind.FilesAndFolders, true),
        new(OperationId.LosslessGToMp3G, Action.LosslessGToMp3G, "Convert Lossless Audio+G to MP3+G",
            "Convert lossless karaoke audio to MP3.",
            "Convert stereo lossless audio, such as WAV or FLAC, to 44.1 kHz MP3. The matching CDG graphics stay intact.",
            OperationSection.KaraokeConversion, OperationInputKind.FilesAndFolders, true),
        new(OperationId.KmaToMp3G, Action.KmaToMp3G, "Convert KMA to MP3+G",
            "Extract a matching MP3 and CDG from each KMA track.",
            "Copy embedded MP3 audio or encode extracted audio to MP3, preserve CDG graphics, and keep the original KMA.",
            OperationSection.KaraokeConversion, OperationInputKind.FilesAndFolders, true),
        new(OperationId.KaraokeToVideo, Action.KaraokeToVideo, "Convert Karaoke to Video",
            "Make a video from a karaoke track.",
            "Turn BIN, ZIP or Audio+G tracks into MP4, MKV or AVI videos with synced lyrics. The original files are kept.",
            OperationSection.KaraokeConversion, OperationInputKind.FilesAndFolders, true),
        new(OperationId.RenameFilesFromInternet, Action.RenameFilesFromInternet, "Rename Files from Internet",
            "The online database has closed.",
            "Online renaming is unavailable because the original database closed.",
            OperationSection.KaraokeConversion, OperationInputKind.None, false),
        new(OperationId.CreateCueAndTextFiles, Action.CreateCueAndTextFiles, "Create CUE/TXT Files",
            "Create track lists for selected folders.",
            "Write TXT track lists for selected folders and CUE sheets for BIN tracks.",
            OperationSection.ValidationAndReports, OperationInputKind.Folders, true),
        new(OperationId.CleanUpFilenames, Action.CleanUpFilenames, "Clean Up Filenames",
            "Tidy karaoke filenames in selected folders.",
            "Tidy filenames while keeping matching audio and CDG files together. Files with conflicting names stay unchanged.",
            OperationSection.NamesAndTags, OperationInputKind.Folders, true),
        new(OperationId.ChangeTrackIdSeparator, Action.ChangeTrackIdSeparator, "Change Track ID Separator",
            "Add or remove the hyphen in a leading Track ID.",
            "Preview the change between ABC123 and ABC-123 and optionally rename the matching audio and CDG entries inside ZIPs.",
            OperationSection.NamesAndTags, OperationInputKind.Folders, true),
        new(OperationId.TagKaraoke, null, "Tag Karaoke Files",
            "Fill in song details from filenames.",
            "Preview and edit album, track, artist and title before saving tags. Audio, video and single-track karaoke ZIPs are supported. The audio and graphics stay intact.",
            OperationSection.NamesAndTags, OperationInputKind.FilesAndFolders, true) { IsTagging = true },
        new(OperationId.NormalizeAudioGain, null, "Normalize Audio Gain",
            "Match loudness, normalize peaks or adjust gain.",
            "Preview gain for loose audio or single-track karaoke ZIPs. Save adjusted copies and any matching CDG in a separate folder.",
            OperationSection.AudioTools, OperationInputKind.FilesAndFolders, true),
        new(OperationId.ChangeAudioKey, null, "Change Audio Key",
            "Shift a track up or down in semitones.",
            "Preview key changes for audio, single-track karaoke ZIPs, and MP4 or AVI videos. Save adjusted copies at the original tempo.",
            OperationSection.AudioTools, OperationInputKind.FilesAndFolders, true),
        new(OperationId.ChangeAudioTempo, null, "Change Tempo for Audio+G",
            "Speed up or slow down karaoke tracks while preserving pitch.",
            "Preview CDG timing for loose audio and CDG pairs or single-track karaoke ZIPs. Save synchronized copies beside the inputs or choose a folder.",
            OperationSection.AudioTools, OperationInputKind.FilesAndFolders, true),
        new(OperationId.ChangeVideoTempo, null, "Change Tempo for Video",
            "Change the speed of MP4 and AVI karaoke videos while preserving pitch.",
            "Preview duration and stream compatibility. Save retimed videos beside the inputs or choose a folder.",
            OperationSection.AudioTools, OperationInputKind.FilesAndFolders, true),
        new(OperationId.RenameByPattern, null, "Rename by Filename Pattern",
            "Change filenames from one pattern to another.",
            "Choose source and destination patterns, preview new names, and keep matching audio and CDG files together.",
            OperationSection.NamesAndTags, OperationInputKind.FilesAndFolders, true),
        new(OperationId.GroupByTrackId, null, "Group by Track ID",
            "Group files or whole folders by track ID.",
            "Preview how files or whole folders will be grouped by track ID ranges or trailing digits, then copy or move them.",
            OperationSection.Organization, OperationInputKind.FilesAndFolders, true),
        new(OperationId.GroupByDiscId, null, "Group by Disc ID",
            "Put tracks from the same disc into one folder.",
            "Preview folders by Disc ID. Optionally normalize the Disc ID in folder names, filenames and matching ZIP entries.",
            OperationSection.Organization, OperationInputKind.FilesAndFolders, true),
        new(OperationId.OrganizeFiles, null, "Group Files Alphabetically",
            "Group files into A–Z and # folders.",
            "Move selected files or files in selected folders and subfolders into A–Z and # folders. Existing letter folders and files with conflicting names stay in place.",
            OperationSection.Organization, OperationInputKind.FilesAndFolders, true) { OrganizeMode = AlphabeticalOrganizeScope.Files },
        new(OperationId.OrganizeFolders, null, "Group Folders Alphabetically",
            "Group immediate subfolders into A–Z and # folders.",
            "Move the folders directly inside each selection into A–Z and # folders. Loose files, existing letter folders and conflicting folders stay in place.",
            OperationSection.Organization, OperationInputKind.Folders, true) { OrganizeMode = AlphabeticalOrganizeScope.Folders },
        new(OperationId.FlattenOneLayer, null, "Flatten One Folder Level",
            "Move folder contents up one level.",
            "Move files and folders up one level, then remove empty subfolders. Items with conflicting names stay in place.",
            OperationSection.Organization, OperationInputKind.Folders, true) { FlattenScope = FolderFlattenScope.OneLayer },
        new(OperationId.FlattenAllLayers, null, "Flatten All Folder Levels",
            "Move files from all subfolders into the selected folder.",
            "Move files from all levels into each selected folder, then remove empty subfolders. Conflicting files and protected or linked folders stay in place.",
            OperationSection.Organization, OperationInputKind.Folders, true) { FlattenScope = FolderFlattenScope.AllLayers },
        new(OperationId.DiscRip, null, "Rip CD+G (Experimental)",
            "Copy karaoke disc tracks to files.",
            "Save CD+G tracks as BIN, Audio+G or ZIP. Requires cdrdao and a compatible disc drive.",
            OperationSection.DiscRipping, OperationInputKind.SingleDisc, true),
        new(OperationId.RestoreQuarantined, null, "Restore Quarantined Files",
            "Return files from Damaged to their original locations.",
            "Choose the Damaged batch's manifest.json to restore its files. Any files already at the destination are kept.",
            OperationSection.ValidationAndReports, OperationInputKind.SingleManifest, true),
        new(OperationId.ValidateKaraoke, null, "Validate Karaoke Files",
            "Check karaoke files for damage and missing pairs.",
            "Check BIN, CDG and ZIP file structure and audio/CDG pairing. The report lists problems and leaves your files untouched.",
            OperationSection.ValidationAndReports, OperationInputKind.FilesAndFolders, true),
    ]);
    public static IReadOnlyList<OperationDefinition> Desktop { get; } = Array.AsReadOnly(All
        .Where(operation => operation.Operation is not (OperationId.OrganizeFolders or OperationId.FlattenAllLayers))
        .Select(operation => operation.Operation switch
        {
            OperationId.OrganizeFiles => operation with
            {
                Label = "Group by Alphabet",
                ShortDescription = "Group files or folders into A–Z and # folders.",
                Description = "Choose files or immediate subfolders and preview their alphabetical destinations before moving them."
            },
            OperationId.FlattenOneLayer => operation with
            {
                Label = "Flatten Folders",
                ShortDescription = "Move items from subfolders into each selected folder.",
                Description = "Choose a depth or all levels, then preview the moves and empty folder removals."
            },
            _ => operation
        }).ToArray());

    public static IReadOnlyList<OperationSection> Sections { get; } = Array.AsReadOnly<OperationSection>([
        OperationSection.Favourites,
        OperationSection.KaraokeConversion,
        OperationSection.Archives,
        OperationSection.NamesAndTags,
        OperationSection.AudioTools,
        OperationSection.Organization,
        OperationSection.ValidationAndReports,
        OperationSection.Recipes
    ]);
}
