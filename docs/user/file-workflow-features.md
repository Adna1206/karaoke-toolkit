# File workflow features

On the home screen, **Processing** groups Karaoke Conversion, Archive Tools and
Audio Tools. **Library** groups Names & Tags, Organization and Validation & Reports.
**Quick access → Recipes** appears when you have saved recipes. Recipe execution
is experimental. Category selection lasts for the current session.

Use **Find an operation** (Ctrl+F) to search names and short descriptions
across categories, including saved recipes. Each result appears once, even
when starred. Press Down or Enter to focus the results. Clear the search
with the × button or press Escape in the search field to restore your previous
selection. Choosing a category also ends the search. Hover over a description
for more detail. Check the selected operation before pressing **Start**.

- **Names & Tags** includes filename cleanup, pattern renaming, Track ID separators and tagging.
- **Audio Tools** includes gain normalization, key changes, and tempo changes
  for Audio+G and video. [Audio Tools guide](audio-gain.md)
- **Organization** includes Track ID grouping, Disc ID grouping, alphabetical grouping and flattening.

Each operation has a star button to add or remove it from **Quick access → Favourites**. This section
appears at the top only when it has visible operations. Favourites use the same
operation instances and execution flow as their original sections, in the usual
operation order. Choices are saved immediately using stable operation identifiers.
Open [experimental disc ripping](disc-ripping.md) from the **Tools** menu.

## Input

Drop folders or karaoke files onto the main window, select folders with **Add Folders…**,
or select individual files with **Add Files…**. These actions add to the
selection and keep the chosen operation. **View…** lists the paths. Select one
or more rows and choose **Remove**, then **Apply Changes**. Cancel or Escape
discards the edits. **Clear** empties the selection immediately. Neither action
deletes files. Typing or pasting a path replaces the selection.

Opening a homogeneous ZIP, BIN, KMA or audio/CDG selection from Explorer can
choose a matching default conversion. Opening input never starts a conversion
automatically.

Selecting an audio file includes its matching CDG source group. Selecting both members
does not convert the pair twice. Other files in that folder are not converted. An
explicit file of the wrong type for the action is rejected rather than causing a
whole-folder conversion. Missing partners are reported as failures.

Folder selections respect recursion. `Damaged` and `.karaoke-job-*` directories are
excluded. Standalone CUE/TXT creation requires folders. Automatic CUE/TXT remains a folder-level
listing and follows the existing setting.

Multi-folder selections create recovery checkpoints for every affected folder before
starting conversion. Following an interruption, those pending folder runs can be
recovered individually. Normal cancellation ends the unstarted runs rather than leaving
them as crash-recovery jobs.

## Convert KMA to MP3+G

Choose **Karaoke Conversion → Convert KMA to MP3+G** and select `.kma` files or
folders. Each successful conversion writes a same-named `.mp3` and `.cdg` pair and
keeps the original KMA. The pair uses the selected overwrite policy and shared
conversion recovery. Automatic CUE/TXT generation is skipped for this operation.

The reader handles interleaved WMA and CDG, separator-based WMA or MP3 with CDG,
and an embedded ZIP containing one matching audio/CDG pair with MP3, WMA or PCM
WAV audio. Embedded MP3 is copied without re-encoding. Mono and stereo WMA or WAV
are encoded as stereo 44.1 kHz MP3 at the saved MP3 bitrate. CDG bytes stay intact.
For recognized MP3 and ZIP layouts, the reader can skip up to 64 KiB of zero
padding before the expected payload. Competing audio/CDG separators require a
verified audio boundary and plausible CDG packets before anything is published.

Tracks with no recognized CDG instructions, unknown graphics instructions, or
more than one second of difference between decoded audio and CDG duration still
publish when the pair passes its structural checks. The activity and report show
a per-track warning. Audio-only, unknown and malformed layouts are reported per
file. Compatibility was checked with generated fixtures. Real KMA files and
lyric playback remain unverified.

## ZIP compression

ZIP operations use SharpCompress. Settings offers Deflate levels 0-9, defaulting
to 5 (Balanced). Level 0 stores files without compression; levels 1-9 trade speed
for smaller files. Stored numeric preferences retain their values when loaded.

BZip2 and LZMA are also available for ZIP creation. The 0-9 setting applies only
to Deflate; BZip2 and LZMA use library defaults. Deflate is recommended for older
karaoke players. Algorithm choices persist in preferences, recipes and recovery.

## Convert Archive to ZIP

Choose **Archive Tools → Convert Archive to ZIP** for non-ZIP files or folders.
Supported extensions are 7z, rar, tar, gz/tgz, bz2/tbz/tbz2, xz/txz, lz and zst;
decoding depends on the archive format and variant. ZIP input is excluded.

The operation preserves member contents, relative paths, empty files/directories
and available modification times. It accepts general archives, not only karaoke
pairs, and does not recursively unpack nested archives. ZIP metadata cannot
represent every source format's permissions, attributes or comments.

Output is beside the source (`album.tar.gz` becomes `album.zip`) using the chosen
ZIP algorithm and Deflate level. Existing-output and Delete Originals settings
apply. No automatic CUE/TXT is generated. General archive contents are checked
during conversion, rather than using the optional karaoke-pair validation precheck.
Payload hashes are verified before publication and requested source deletion.

Encrypted, multi-volume, linked, unsafe and duplicate-path entries are rejected;
members must be smaller than 4 GiB. Failed items can be retried. Cancellation keeps
the current source. Tests include TAR, TGZ, GZip, solid/encrypted 7z, output
algorithms, source retention, overwrite, cancellation, retry and checkpoint resume.

## Conversion progress

The footer animates beside **Scanning for source files…** while a fresh
conversion builds its source list. You can cancel during the scan. If storage
is slow, the scan can stop once the current directory read returns. The activity
view shows completed items out of the batch total once processing starts.

## Pause and resume

Green progress bars and a play symbol in the footer show an active run.
Choose **Pause** beside **Stop** on the main progress screen. This works
for conversions, Repack ZIP, validation, tagging, renaming, organization,
Audio Tools and recipes, including retries and resumed batches.

- **Pause** changes to **Resume** immediately. While the amber footer says
  **Pausing at the next safe point…**, the progress bars can still advance.
  Choose **Resume** to withdraw the request. A long encode can finish its
  current item first. If that was the last item, the run can finish without
  pausing.
- When the footer says **Processing paused.**, both progress bars turn amber
  and hold their positions. Elapsed time, remaining time and throughput
  exclude the pause. Choose **Resume** to continue the same run.
- **Stop** ends the run even while paused. Completed changes remain in
  place. The report records the cancellation. To resume later, leave the
  window open and paused. See [crash recovery](crash-recovery.md) for interruptions.

The app can pause during discovery, between groups or before an overwrite
review. It keeps a group together when publishing files, such as moving
an audio file and its CDG. Previews, disc capture and quarantine actions
use separate controls.

Each window controls its own run. The desktop, CLI and MCP block overlapping
input and output folders, including parents and subfolders. A paused run keeps
its reservations. Use **File → Check for interrupted runs…** to choose a
saved job after a crash. See [recovery in multiple windows](crash-recovery.md#multiple-windows).

## Review existing conversion outputs

**Settings → File processing → Existing output files (including CUE/TXT)** applies to
standalone desktop conversions, archive extraction and repacking, Audio Tools
and disc ripping. The default is **Ask at end of batch**. Each track and its
companion files share one decision.

| Choice | When an output already exists |
| --- | --- |
| Ask at end of batch | Review all conflicting groups together after processing. |
| Skip existing outputs | Keep the existing group and report a skip. |
| Replace existing outputs | Replace the existing files after verification. |
| Fail — keep existing files | Report the affected group as failed and continue with safe groups. |

With **Ask at end of batch**, operations publish outputs without conflicts as they finish.
They keep new outputs with conflicts in temporary staging. At the end, one review
lists the conflicting groups across the selected folders, including existing
automatic CUE or TXT outputs where applicable. Select individual groups to
replace, or use **Skip all** and **Replace all** to set the choices together.
Select **Apply choices** to publish the staged replacements and discard the
staged outputs for unchecked groups. Unchecked groups keep their existing files.

Matching outputs for one track are kept together. **Stop operation**
discards unpublished work and keeps completed changes. If a source or an
observed destination changes while the review is open, publication of that
group fails and the affected files are kept in place.

Moves, renames and grouping protect occupied destinations even with **Replace**
selected. The desktop skips isolated occupied groups and shows structural
conflicts in the preview. [Recipes](recipes.md) save their own step policies.

## Repack ZIP

Choose **Archive Tools → Repack ZIP** for selected ZIP files or
folders containing ZIPs. Folder input follows the recursion setting. Click **Start**
to preview the ZIPs. Select a row to compare the current and proposed paths inside
that ZIP. Check the archives to repack, then click **Repack ZIPs**. The preview
reads directory metadata without extracting the files. **Refresh** scans again.
Unreadable archives and conflicting names are marked as skipped.

**Settings → ZIP archives → Rename audio and CDG when repacking** is on by
default. If a ZIP contains exactly one supported audio file and one CDG, both
take the output ZIP's base name. Their folders and extensions stay intact.
Other files keep their names. If either part is missing or there are multiple
candidates, the ZIP is repacked with its existing names. Turn renaming off
to preserve all names, including when a proposed name conflicts with a folder.

| Output choice | Resulting ZIP | Example contents |
| --- | --- | --- |
| Replace original ZIP | `ABC.zip` | `ABC.mp3`, `ABC.cdg`, `cover.jpg` |
| Save a copy beside the original | `ABC (repacked).zip` | `ABC (repacked).mp3`, `ABC (repacked).cdg`, `cover.jpg` |

The preview starts with the saved ZIP settings and **Delete Originals** preference
(replace by default). Changes in the preview apply only to this run.
The defaults are **Deflate, level 5**. Deflate is recommended for legacy karaoke
players that cannot read other ZIP compression methods. Choosing BZip2 or LZMA still
uses that setting, but may not improve compatibility with those players.

All member contents and directory structure are preserved, including extra files,
empty files and empty directories. No audio is re-encoded. Replacing the original
publishes the verified ZIP without a second overwrite prompt. An existing copy
follows the normal Ask/Skip/Replace/Fail policy. Automatic CUE/TXT
generation does not apply. Selecting ZIP files keeps this operation selected.

Source payloads are checked against ZIP CRCs, then the new archive is checked against
the original payloads before publication. Unsafe or duplicate paths, encrypted or
split archives, corrupt members and members of 4 GiB or larger are rejected. Repacking
does not repair corrupt audio/CDG content or guarantee compatibility with every player.
Cancellation, failed-item retry and crash recovery use the standard conversion workflow.

## Selecting items in operation previews

While a scan runs, the **Source** and **Scan details** columns show what the
tool has read so far. Hover over a name to see its path. Short scans may go
straight to the final preview.

- Audio tools show measurements, tagging shows current tags, and ZIP repacking
  shows entry counts.
- Folder operations show directories and the number of entries read, including
  entries that may be excluded later. Renaming and grouping can also show
  proposed names or destinations as they are checked.

Wait for the final table or tree before selecting work. The tool can still
find conflicts between items during the scan. **Refresh** starts a new scan.

The previews for filename cleanup, pattern renaming, alphabetical grouping, Track ID and Disc ID grouping,
tagging, and audio adjustment start with ready items checked. Audio+G tempo tracks
that need catch-up require individual approval. Clear a
row to leave it out of the run. The checkbox in the table header clears all
ready rows when they are all checked and selects all when none or some are
checked. A dash shows a partial selection. The status bar shows the selected
count when any ready rows are unchecked. The apply button needs at least one
checked item.

Grouping and renaming select related files together, so a loose audio/CDG pair
stays together. In the alphabetical, Track ID and Disc ID destination trees, a folder's
checkbox selects or clears its entire branch, including collapsed items.
Sibling destinations appear together. Destinations in different locations
show the paths that distinguish them.
Skipped items have a separate table with their reasons. Refresh keeps your
choices for items still in the preview and checks newly found items by default.

## Group files and folders

Choose **Organization → Group by Alphabet** and select a mode in the
preview. **Files** groups selected files and files inside selected folders and
their subfolders into A–Z and `#` folders. **Folders** moves the immediate
subfolders of each selected folder into those groups with their contents.

In **Files** mode, **Ignore leading ‘The’** groups `The Example.mp3` under E.
**Skip leading Track ID** starts sorting after a recognized leading ID and the
selected separator. For example, `ABC-0000 - Freddie Hart - Song.zip` goes to F
with ` - ` selected. Choose ` - `, `. `, ` – `, `_`, or **Whitespace**, or type
a custom separator. Spaces in custom punctuation separators count. **Whitespace**
matches one or more spaces or tabs. Filenames without a complete ID followed by
the separator are grouped using the full name. **Ignore leading ‘The’** also works
on the text following the ID. The move keeps the original filename.

Changing a grouping option updates the preview after a short pause.
You can keep editing while the previous results are visible. **Move items**
becomes available when the latest preview is ready. Use **Refresh** to rescan
the inputs. Review the destination tree and skipped items before choosing
**Move items**. Select a letter folder to include or exclude all its items.
Hover over an item to see its full source and destination paths.
Drag the divider above the skipped items to resize or hide that pane.
The run uses the approved list. A source that disappeared or a destination
that became occupied keeps the affected group in place, including a matching
audio/CDG pair. See [Group by Track ID](track-grouping.md) for numeric
range and trailing-digit grouping.

## Group by Disc ID

Choose **Organization → Group by Disc ID** with karaoke files or folders selected.
The preview groups `ABC1234-12 - Artist - Title` and
`ABC-1234-12 - Artist - Title` into an `ABC1234` folder beside the source files.
Each source folder has its own groups. **Include subfolders** applies the same
rule within each scanned folder. Tracks already inside an equivalent Disc ID
folder stay there, so repeated runs avoid creating nested copies of that folder.

- **Normalize Disc ID in folder names** starts on. It removes the separator
  between the catalogue prefix and its number for newly generated folders.
  Turn it off to group by the Disc ID as written in each filename.
- **Normalize Disc ID in filenames** starts off. Turn it on to change
  `ABC-1234-12 - Artist - Title` to `ABC1234-12 - Artist - Title`. Leading
  zeroes, track digits, and the rest of the filename are preserved. Loose audio
  and CDG files move together.
- **Rename audio and CDG inside ZIPs** starts on and is available when normalizing
  filenames. It gives a matching audio/CDG pair the final ZIP's base name while
  preserving extensions, internal folders, and extras such as artwork. Clear it
  to normalize the ZIP filename and move the archive byte for byte.
- **Uppercase Disc ID** starts off. It applies to the normalization options
  you select. For example, with filename normalization alone,
  `Abc-1234-12 - Artist - Title` becomes `ABC1234-12 - Artist - Title`
  inside the `Abc-1234` folder.

**Automatic** expects a leading Disc ID with a catalogue prefix and digits
followed by a separate track number. If a name such as
`ABC-1234 - Artist - Title` is ambiguous, choose the matching filename pattern,
such as `%DISC% - %ARTIST% - %TITLE%`. The destination tree and skipped items
show the proposed moves, ZIP entry changes and conflicts. Clear any items or
branches you want to leave in place. Existing destinations are protected and
ambiguous ZIPs are skipped when renaming entries inside ZIPs.

The approved plan uses [file move recovery](crash-recovery.md). See the
[CLI](cli.md#disc-id-grouping-and-filename-patterns) and
[MCP](mcp.md#group-by-disc-id-and-rename-by-filename-pattern) options.

## Clean Up Filenames

Choose **Names & Tags → Clean Up Filenames** for files, folders or a mixture.
The preview shows current and proposed names together. For example,
`abc123-01_some__song.MP3` becomes `ABC123-01 Some Song.mp3` with the defaults.

- Replace underscores with spaces (default) or apostrophes, remove them or keep them.
- Choose title case (default), uppercase, lowercase or the original spelling.
  **Preserve uppercase words** keeps words such as `ABBA` in title case.
- Recognized leading Track IDs default to uppercase and extensions to lowercase.
  Both can also keep their original case.
- Duplicate spaces and surrounding whitespace are removed by default.
  **Normalize separator spacing** turns dashes next to spaces into ` - `
  and leaves embedded hyphens such as `ABC123-01` alone.
- **Rename audio and CDG inside ZIPs** starts off. For a ZIP being renamed,
  it matches the single audio and CDG filenames to the new ZIP stem.
  Check the member paths below the ZIP row before applying.

Edits update the preview after a short pause. Use **Refresh** to rescan.
Conflicts and invalid names appear above unchanged items in the skipped table.
Check or clear a pair together, then choose **Clean Up Files**. Applying saves
the cleanup settings for the next desktop session. **Reset defaults** restores
the original rules. **Include subfolders** starts from the general preference.

[CLI](cli.md#clean-up-filenames), [MCP](mcp.md#clean-up-filenames) and
[recipe steps](recipes.md) use their own settings.

## Change Track ID Separator

Choose **Names & Tags → Change Track ID Separator** with a folder selected.
Choose **Add hyphen** to change `ABC123 - Artist - Title` to
`ABC-123 - Artist - Title`, or **Remove hyphen** for the reverse. The
preview shows the proposed names and groups matching loose audio and CDG
files for approval.

**Rename audio and CDG inside ZIPs** starts off. Turn it on to give the
audio and CDG entries in a supported single-track ZIP the new ZIP's base name.
The preview shows the proposed member names. Extras such as artwork keep
their original names and contents.

## Rename by Filename Pattern

Select karaoke files or folders and choose **Names & Tags → Rename by
Filename Pattern**. Pick a **Source pattern** that describes the current names
and a **Destination pattern** that describes the new names. Both fields accept
built-in patterns and custom text. The preview updates after you pause editing
the settings on the left, including **Include subfolders**. Use **Refresh** to
rescan the inputs. Hover over a name in the preview table to see its full path.
Drag the divider above **Skipped items** down to shrink or hide it,
and back up to see it again. Select **Rename Files** when the preview is ready.

For example, to rename `ABC 20-02 Song Title - Song Artist.mp3`:

1. Set the source to `%DISC%-%TRACK% %TITLE% - %ARTIST%`.
2. Set the destination to `%DISC%-%TRACK% - %ARTIST% - %TITLE%`.
3. The default options produce `ABC20-02 - Song Artist - Song Title.mp3`.
   Turn off **Remove spaces from Disc ID** to keep `ABC 20`. Turn off
   **Uppercase Disc ID** to retain the source casing, such as `Abc`.

The track keeps its original digits, and the destination must use fields that
the source provides. Matching audio and CDG files are renamed together, even
when only one of the pair is selected. File contents and extensions are
preserved. The **Skipped items** pane shows why an item will stay in place,
including unmatched names, occupied destinations, and multiple inputs targeting
the same name. If either member's destination is blocked, the whole pair stays
in place. **Rename Files** runs the ready items and records skip reasons in the
activity log and report. The run rechecks the approved paths and skips a group
if its source disappears or a destination becomes occupied. Interrupted
renames use [file move recovery](crash-recovery.md). See the
[CLI](cli.md#disc-id-grouping-and-filename-patterns) and
[MCP](mcp.md#group-by-disc-id-and-rename-by-filename-pattern) options.

**Rename audio and CDG inside ZIPs** starts off for each run. Turn it on to
give both members the new ZIP's base name while keeping their extensions and
internal folders. The preview shows changed member paths below the ZIP name.
The operation rebuilds and verifies the archive, preserving member payloads
and the names of extras such as artwork. It skips ZIPs with multiple tracks,
an incomplete pair, or unsupported archive contents. When the option is off,
the operation renames the ZIP file directly.

## Flatten Folders

Select one or more folders and choose **Organization → Flatten Folders**.
**Levels to flatten** defaults to `1`. For `Root/A/B/C/song.zip`, one level
moves `B` intact into `Root`, two levels move `C` intact into `Root`, and three
levels move `song.zip` into `Root`. **All levels** brings descendant files
directly into each selected root. Items already in those roots stay in place.
Nested selections covered by a selected ancestor are processed once.

Expand the **Source** column to see the moves and their **Destination**.
Ready moves start checked. Clear an item or a source branch to leave it in
place. Matching loose audio and CDG files share a checkbox choice. The preview
updates **Folders to remove** as you change the selection. A partially selected
root retains unrelated empty folders. The run checks each planned removal again
and removes the folder only if it is empty.

The **Skipped items** table explains occupied names, duplicate destinations,
and protected or linked items. The run uses the approved final paths and
rechecks for changes. Cancelling leaves completed moves in place. Use the
depth control in Desktop, `--levels` in the CLI, or `flattenLevels` in MCP.
Recipes offer one-level and all-level steps.

## Experimental disc ripping

Experimental CD+G ripping uses cdrdao. Windows x64 bundles the reader. Linux and
macOS use an installed executable.
See [disc ripping](disc-ripping.md) for capture behaviour, synthetic tests and hardware limits.

## Completion reports

TXT and JSON run reports share headers with the application name/version, date, time
(including UTC offset), and report type. CUE sheets and TXT track listings use the same
fields. Only CUE headers use `REM`, the format's comment marker; plain TXT files do not.
The version comes from the built assembly, and the timestamp remains fixed when a
run report is saved again.


**View Last Run Report…** shows successes, skips, failures, messages and output paths. Filter the
list, select a result and use **Open output folder**, or save a TXT/JSON report.
**Retry failed** uses only the failed groups and the original run's settings and
overwrite policy. Automatic metadata failures retry metadata without needing a source
ZIP/BIN that was already deleted successfully. A retry's report describes that attempt.

Reports are in memory until saved. Starting another operation replaces the prior report;
automatic report history is not included. The **View Last Run Report…** footer button
appears only on the run screen when a report is available and the window is idle.
From Home, use **File → View Last Run Report…**. The menu command stays
disabled until it can be used.
Restoration is available separately under **Validation & Reports**, including after
reopening the app.

After completion or cancellation, use **Back** to return to the operation
list and **Start** another run. **Retry failed** remains available in the report
when failed groups can be retried.
During processing, **Back** or **Exit** asks whether to keep working or stop
and leave. A running operation continues while you decide. For a paused run,
**Keep paused** returns to the progress screen without resuming. After confirmation, the
app waits for a safe stopping point. For work without cancellation, it offers
to leave after the operation finishes.

## Remember the last input folder

Enable **Remember last input folder** under **Settings → File processing → Input**.
After you pick an input, Add Files and Add Folders suggest the
selected folder or the first selected file's parent. The picker still asks you
to choose inputs. Turning the option off clears the saved folder.

## CUE and TXT output names

Under **Settings → Output naming**, set names for
TXT track listings and CUE sheets. Enter a fixed name or use `{folder}` to insert
the output folder name. The default `{folder}` produces `Party Mix.txt` and
`Party Mix.cue` in a folder named `Party Mix`. The fields preview each filename,
and **Reset output names** restores both defaults. Apply or OK saves the changes.

Standalone generation, automatic conversion listings and disc ripping use these
names wherever they generate CUE/TXT. The app adds `.txt` or `.cue` and validates
each resulting filename. Existing outputs follow the selected overwrite policy.
Recovery uses the names saved with the run.

## Windows Explorer

Windows Setup enables Explorer integration for a new user profile. Existing
preferences and the first Setup decision are kept outside the install directory,
so a later Setup preserves the current registration, including a manual removal.
Portable launches leave registration to the Settings buttons.

Use **Settings → Integrations → Windows Explorer → Enable / update** to register **Open in Karaoke Toolkit**
for folders, folder backgrounds, ZIP/BIN/CDG and supported audio extensions. This is a
per-user classic context-menu command, normally under **Show more options** on Windows
11. It uses no administrator access and does not change default file associations.

**Remove** removes only Toolkit-owned entries. Enable/update again after moving the
application. These buttons apply immediately, independently of Options OK/Cancel.
The Explorer command handles one selected item; use Add Files… or drag-and-drop for a
multi-file selection. A compiled application executable must be present.

## Validation and Damaged

Choose **Validate Karaoke Files** in the operation list and press **Start** to read
files without converting or moving them. Validation is a standalone operation, not
a separate main-panel button. It reports:

| Status | Meaning |
|---|---|
| Valid | Supported structure checks passed. |
| Incomplete | Audio or CDG partner is missing; the existing file may be usable. |
| Ambiguous | Multiple matching audio/CDG candidates exist. |
| Damaged | ZIP integrity, BIN sector size, CDG packet size or empty-media checks failed. |
| Unsupported | The archive layout or feature is unsupported; extra files may be usable. |
| Unreadable | Access failed or files changed during the scan. |

Validation and conversion show an animated footer bar while finding source
files. Once the source count is known, the item and total progress bars show
processing progress.

ZIP checks read entries and verify CRCs without extracting. BIN/CDG checks verify
sector/packet structure. Validation does not decode audio, listen to tracks, render
graphics or certify sync/quality. Non-ZIP archives are reported as unsupported and
can be processed with Convert Archive to ZIP. A structurally valid result has its
limitations in the message. Cancellation returns findings collected so far.

**Settings → File processing → Validate inputs before conversion** enables an additional
read-only check of each source group immediately before conversion. A group with an
issue is reported as failed and remains unchanged; other groups continue. This setting
defaults to **off**. Conversions already perform mandatory integrity/publication
checks; this preference adds a separate validation pass. Those mandatory checks remain
enabled regardless. The preference persists and is retained for retries and crash recovery.

No result causes an automatic move. In Results, explicitly select issues and choose
**Move selected to Damaged…**, then review the file list and confirm. Both members of
a matching pair move together. Valid/unreadable findings cannot be moved this way.
Files are fingerprinted again before moving; changed files are refused. The
footer shows an animated bar while moving files to Damaged or restoring them.

Each group goes to `source-root/Damaged/<unique-batch>/files/<original-relative-path>`.
The unique batch prevents name collisions. A `manifest.json` is written before the
first move. A failed pair move attempts to restore members already moved; if restoration
is blocked, the manifest and remaining files are retained and the failure is reported.
Existing files are never overwritten.

Use **Validation & Reports → Restore Quarantined Files** and select that manifest to restore originals.
This also handles an interrupted move/restore. It checks hashes and refuses to overwrite
replacement files. Keep the manifest with its batch directory, at the original source
root, until restored. Quarantine manifests are restored explicitly; they do not trigger
the conversion crash-recovery startup prompt. Scan again after restoring.

## Verification

The automated suite covers exact selection scope, multi-folder processing, pair
deduplication, saved retry settings, metadata retries, validation categories and CRCs,
read-only scans, exclusions, move/restore hashes, collision refusal, pair rollback,
interrupted quarantine and report exports. Explorer registration/removal is tested in
an isolated temporary registry branch, without installing live Explorer entries.

For the shared suite and verification commands, see
[test structure](../development/test-structure.md). A named artifact build can avoid replacing
binaries used by a running development instance:

```powershell
dotnet test KaraokeToolkit.Tests/KaraokeToolkit.Tests.csproj -c Release -p:ArtifactBuildName=StandaloneTests -p:UsedAvaloniaProducts=
```

The [backlog](../todo.md#planned-features) tracks adding previews to more
conversion and file-management workflows.
