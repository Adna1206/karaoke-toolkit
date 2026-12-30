# Crash recovery

The app offers **Recover and resume**, **Later**, and **Abandon interrupted run…** when it finds an
interrupted run. Before changing files, the desktop checks the selected folders
for recovery, including nested folders when recursion is enabled. It also checks
indexed runs for overlapping inputs and destinations, even when their journals
are in another folder.
The status area shows “Checking for interrupted runs…” and an animated bar
while searching selected folders or checking the saved-run index at startup
or through **File → Check for interrupted runs…**. Nothing resumes automatically.
Turn off **Check for interrupted runs on startup** to skip the startup check.
Manual checks and checks before file changes stay available.

During recovery the main window explicitly shows **Recovery mode** and prefixes the
operation title with **Recovery**. The saved action, conversion options, overwrite
policy and source list are used, even if current settings have since changed.
Completed, failed and skipped source groups are not attempted again. With batch
continuation enabled, the interrupted group and remaining groups continue.
Automatic CUE/TXT generation also has checkpoints.
Conversion recovery uses the saved source list directly. New files added after
the original scan are left for a subsequent run.
The footer bar animates while the app checks saved files and interrupted
publication before item processing resumes.

For standalone desktop conversions and Audio Tools using **Ask at end of batch**, conflicting outputs wait in
disposable staging until the batch review. An interruption before publication
leaves those source and destination files in place. Recovery can regenerate
the unpublished outputs and review the remaining conflicts again. Published
groups retain their existing receipts and are skipped on resume.

Recipes and tagging use the same startup/Recover prompt. A recipe checkpoint stores
its complete definition/settings snapshot, completed-step reports, next input scope
and current child conversion or move plans. Recovery offers one parent recipe,
resumes its interrupted work, then continues later steps; it does not depend on the
recipe still existing in the library. A tagging checkpoint stores the accepted
preview (including manual corrections) and run options, skips completed files and
continues the batch without asking for a new pattern.

[Audio Tools](audio-gain.md) save the approved plan under the chosen output
folder or, when using input folders, in an input folder. Recovery checks the
publication state and uses the saved adjustments and source fingerprints.
Loose audio and its matching CDG publish as a group. A video or karaoke ZIP
publishes as one file.
Key and tempo changes keep the source files by default. With **Delete originals**
enabled, the operation retires the originals in their own folder and keeps
recoverable backups until the change is recorded. When the destination is
different, the workflow records and verifies the published outputs before
retiring the originals. Recovery verifies those outputs again before resuming
an interrupted removal.
For CDG tracks approved for video export, recovery retains the chosen video
settings and checks the timing limit again before rendering. These exports
keep the original files.
Resume a tempo change from the desktop to use its saved timing settings and approved tracks.

If saving a completed recipe step fails, the previous checkpoint and its
operation records remain available through **Recover**. Once the filesystem
problem is resolved, recovery uses those records to recognize work already
published. If the saved step ended in failure, cancellation or an empty result,
recovery honors that stop before starting another step.

**Later** leaves files and journals untouched and does not start a fresh operation over
the interrupted run. Use [Pause and Resume](file-workflow-features.md#pause-and-resume)
to take a break with the app open. **Stop** ends the run and discards unpublished
work. Recovery handles unexpected termination and retained publication failures.

Track grouping saves the source and destination paths and verification fingerprints for
each planned group in a workflow journal under the destination root. Copy
stages and verifies a full group on the destination volume before publishing.
Move uses a same-volume rename without replacement. Resume verifies a partial
group and finishes publication using the saved paths. It does not rescan the
input selection. Desktop, CLI and MCP can resume these jobs. Plan revalidation
happens before the first item is published. The default captures source
fingerprints as each group begins. When the desktop groups files into several
selected folders, one journal records the whole batch and copies stage under
their respective destination roots. Recursive Track ID moves save the selected
source folders. After the moves finish, including on resume, cleanup checks the
original paths of successful moves for empty subfolders below those selections.
Standalone flattening and alphabetical
organization also save their move plans for recovery. The desktop flatten plan
saves the chosen final paths and planned empty-folder removals. Recovery checks
emptiness again before any pending removal. Rename by Filename Pattern saves its approved
same-folder paths and can finish a partially renamed audio/CDG pair. Desktop Change Track ID Separator and
[Clean Up Filenames](file-workflow-features.md#clean-up-filenames) use the same
checkpoint. Cleanup also records unchanged companions for case-only changes.
Recipes and legacy folder cleanup use folder transactions. With
**Rename audio and CDG inside ZIPs** enabled, the plan also saves member paths.
The run stages and verifies each rebuilt ZIP, then uses a file transaction to
publish the new ZIP and retire the original together. Recovery settles that
transaction before continuing the saved rename plan. Group by Disc ID uses the
same move checkpoints. If filename normalization rebuilds a ZIP, its transaction
saves the approved child folder and verifies the output there before retiring
the original's backup. Recipe steps save their
plan in the recipe journal.

Standalone moves, renames, and Track ID grouping copies write the full plan
once before processing. They flush a small record when a group starts and when
it finishes. Copies also record the verified staged group before publishing any
member. Recovery replays complete records. If a copy was interrupted before
its preparation record was complete, recovery rebuilds the staging from the
originals. Earlier standalone move and grouping copy journals require the
version that created them. Complete interrupted runs before upgrading.

Standalone conversions save the batch plan before processing and append
checksummed progress records as items start, stage outputs, and finish. Recovery
replays complete records and ignores a partial final record. Each file
transaction keeps its own publication and backup journal. Recipe conversions
record progress in the recipe-owned run snapshot.

The desktop footer shows an animated bar during “Preparing recovery.” With
content verification and **Before the batch starts**, preparing the move plan reads
every source file, including audio and graphics sidecars. It then saves the plan to disk.
Preparation time depends on total bytes and storage speed. The number of
tracks alone does not predict the wait.

Flattening records a failure and continues if it cannot inspect or remove a
child folder during empty-folder cleanup. The folder stays in place and the
failure appears in the run report. Move or verification failures that may
leave a partially published group still stop the run for recovery.

**Abandon interrupted run…** asks for confirmation, then removes the selected
run from recovery prompts. The app keeps its journal and recovery files for
manual inspection. File changes already made stay in place. A pending file
transaction can still block writes to protect retained originals and backups.

## Recovery settings

**Continue batch after recovery** defaults to on for new standalone conversions,
tagging and file moves. When off, **Recover interrupted item** reconciles any
pending publication and leaves the rest of the batch for a new run. A partial
file move or grouping copy can finish using the saved group checkpoint. If the
app cannot verify the interrupted state safely, it keeps the journal for manual
review. The setting is saved with the run. Recipes still resume as a workflow.

**Settings → Recovery** has two verification defaults for new standalone runs.

| Setting | Default | Covers |
| --- | --- | --- |
| **Same-drive moves and renames** | **Metadata only** | Group by Alphabet, ordinary Group by Disc ID moves, Group by Track ID in Move mode, flattening, and filename-only renames. |
| **Copies and file writes** | **xxHash128** | Group by Track ID in Copy mode, media conversions, ZIP repacking, ZIP member renames, and tagging publication. |

Each setting offers **xxHash128**, **SHA-256**, **Metadata only**, and
**No verification**. Metadata checks compare file size and last-write time.
Directory metadata checks also compare the paths in the tree. Same-drive
moves and renames can resume with matching metadata. Interrupted copy or file
publication may require manual recovery when it lacks content fingerprints.
No verification keeps path and transaction checks. Existing recovery jobs use
their saved verification. Audio Tools use the verification saved in their
approved workflow, and recipes use their workflow checkpoint.

The shared IDs are `recovery.move-verification` for moves and `recovery.verification`
for writes. Change them in Desktop, [CLI](cli.md#recovery-settings-for-new-runs),
or [MCP](mcp.md#requests-and-settings).
The shared IDs are `recovery.batch-resume` and `recovery.check-on-startup`.
CLI and MCP can set the Desktop startup preference through the shared profile.
Headless recovery discovery remains an explicit command or tool call.

**When to start checking for file changes** sets when standalone media
conversions, file moves, renames and grouping copies capture their source
fingerprints.

- **Before the batch starts** is more robust because it can
  detect edits to files while they wait.
- **When each item starts** is the default and starts faster with content verification. It uses the
  source as it exists when its group begins. Grouping copies and conversion
  staging can hash the source bytes during the copy.

Both options validate the plan and check each result at the selected verification
level. Conversion batches that check up front capture each input group,
including its matching audio sidecar, across the whole selection before
converting anything. Each staged input is compared to that saved baseline.
Conversions use the selected verification mode for input checks, staging,
and publication in both timing modes. Archive structure, CRCs, and media
format checks still apply where required.
Conversion verifies the staged file, then checks the original again before
publishing any output or removing any source.

Recovery uses the timing saved with the run. Older conversion journals without a
baseline use **When each item starts**. The shared setting ID is
`recovery.check-timing` with values `BeforeBatch` and `BeforeItem`.

Unverified moves and interrupted grouping copies without content fingerprints
require manual review. Successful runs clean up their records. An interrupted
conversion publication without content fingerprints also requires manual review.
A conversion interrupted between publications can
resume according to its saved batch continuation setting. An older journal
without a verification mode uses SHA-256.

Tagging verifies the previewed source and media payload with SHA-256. Recipe-owned
conversions and quarantine use SHA-256. Standalone validation records SHA-256
fingerprints for quarantine.

## Batch failure handling

Continue processing when an item failure is isolated and the affected item
is in a known safe state. Collect the failures in the final run report and
show a red completion status if any item failed. Stop and retain recovery
data if a group may be partially published or its state cannot be verified.

Conversions, tagging and disc ripping generally continue after isolated item
failures. Approved grouping and rename previews skip an affected group if
its source is unavailable or its destination is occupied before publication.
Flattening continues after isolated empty-folder cleanup failures. A recipe can
finish the current step's batch, and a failed step prevents later steps from
starting.

## File handling

- Interrupted staging: originals have not moved; discard disposable staging and restart
  that group.
- Interrupted publication: verify all staged outputs, published outputs and numbered
  backups against the journal's SHA256 hashes, then finish publishing the group.
- Interrupted rollback: finish restoring the originals, then retry that group.
- Publication already checkpointed: retain its outputs and finish removing staging.

Changed, missing or unexpected files block recovery. The error is shown and recovery
files are retained. Do not delete `.karaoke-job-*` folders while recovery is pending.
Damaged run journals are shown as needing inspection and cannot be resumed from the
dialog. Old journals from before this feature lack the necessary hashes and require
manual inspection; they are never automatically applied. A folder with a retained
transaction journal is protected against a fresh transaction.

### Workspace cleanup

Resolved transactions and completed run/workflow checkpoints use bounded cleanup
retries. Cleanup clears the read-only attribute only inside the disposable workspace,
deletes its journal last, and reports persistent failures with the remaining path.
Pending transaction cleanup keeps its owner checkpoint resumable. Recovery accepts
partially removed backups after committed publication while still verifying outputs.
If removing the final directory fails, cleanup attempts to restore its journal.

Deletion, attributes and retries use portable .NET APIs. Windows cloud placeholders
are recognized through an OS-guarded metadata query; symbolic links, junctions and
unknown reparse providers are refused. There is no external utility dependency.
Linux/macOS runtime cleanup has not been verified.

Startup discovery does not sweep historical orphan transaction folders without
owner journals. A missing journal alone does not establish that backups are safe to
delete. Persistent cleanup failure for an already finished run/workflow is reported,
but its metadata folder is not presented as an unfinished job.

## Storage and guarantees

The source root contains `.karaoke-job-run-<id>/run.json`, plus a lease file. Each
publication uses `.karaoke-job-<id>/recovery.json` and a `backups` subdirectory.
These directories are excluded from recursive media scanning. A small index under
`%LOCALAPPDATA%\KaraokeToolkitData\Recovery` on Windows lets startup find runs without scanning drives.
Folder discovery also works if that index is missing. Keep the source folder at its
original path until recovery is complete; unavailable drives must be reconnected.

Recipe/tagging checkpoints live in `.karaoke-job-workflow-<id>/workflow.json` in
the first source root. Their index also covers other selected roots in a multi-folder
launch. Child conversion journals remain underneath their own source folders but
are owned by the recipe, so startup presents the whole recipe once. The source roots
and pending outputs are validated before resuming. Folder-moving recipe steps retain
their original item groups, target paths and hashes; completed moves are recorded
before progress is reported. A crash between a rename and its receipt is reconciled
from the verified source/target state, without rebuilding a plan from the altered tree.

Journals use flushed temporary files and replacement; staged outputs are flushed before
originals are moved. Windows checkpoint replacement briefly retries access/sharing
conflicts while preserving the old journal. Persistent failures still stop the write.
A completed-group checkpoint is saved before backups are deleted.
Recovery rejects linked paths and paths outside the recorded root.

This is process-crash recovery, not a guarantee of atomic multi-file updates during
hardware failure or sudden power loss. Filesystem/storage durability and unrelated
applications changing files concurrently remain outside the application's control.

### Multiple windows

The desktop, CLI and MCP share Core's folder reservations. For example, if
the desktop is using `ABC/Disc 1`, the CLI can work in `ABC/Disc 2`. Any
client trying to use `ABC`, `ABC/Disc 1` or one of its subfolders must wait
until the reservation is released. This applies to both inputs and outputs.
The desktop shows **Folder in use**, CLI exits with code 1, and MCP returns
a tool error. Choose separate folders or retry after the other run finishes.

- Selecting a file reserves its containing folder, since the operation may
  need companion files, metadata or new outputs. This applies even with
  recursion off. Validation, dry runs and plans hold their folders for the
  duration of the check. Starting a run checks the folders again.
- The desktop reserves inputs before opening a preview. **Pause**, **Resume**
  and **Stop** affect only that window. A paused run keeps its reservations.
- A destination chosen in a preview is checked against other inputs and
  destinations before applying the plan. The reservation lasts through
  processing, pauses and overwrite decisions. Close the preview, let the
  operation finish or stop it before trying again.
- Recipes hold their reservations across steps. Recovery checks the saved
  inputs and destinations, even if the current selection is different.

### Shared libraries

On Windows, use the same SMB share on every computer. A mapped drive such
as `K:\ABC` and its UNC equivalent `\\server\music\ABC` use the same server
path, even if another computer uses a different drive letter. Saved jobs
use UNC paths. Use the same server and share names when recovering. Separate
exports of the same files, server aliases and sync services can give different
views of the library. Other programs do not participate in Toolkit reservations.

The first write-enabled reservation creates `.karaoke-job-shared` at the
share root. This reserved directory contains a `leases` file and temporary
recovery index entries. Give participating users access to this directory
and the folders they process. If the share root is restricted, the share owner
can create the directory and an empty `leases` file in advance. Validation
and dry runs require the file to exist and do not create it. Unavailable
shared locks stop the operation. The server must enforce byte-range locks.
Keep the coordination directory intact, including when the library is idle.

For an interrupted job on another computer, select a participating source
or destination folder and choose **File → Check for interrupted runs…**. In
the CLI use `recovery-list` with a folder, or pass the folder to MCP
`list_recovery`. Startup and unscoped discovery check the local profile.
The shared index points to the original journal. No media or checkpoint
is copied between computers. Recovery rechecks and reserves the saved folders
before acting. Recover jobs spanning separate storage roots on the original
computer to avoid mistaking another computer's local files for the originals.

On exit, including a crash, the open handles release the locks. After a
network disconnect, the server may keep a handle while waiting for reconnection.
Retry after connectivity returns. Never remove the lock file to force access.
Use recovery for unfinished work. Check that the original client has stopped
before resuming after a network interruption.

Ordinary local folders use the local temporary lock directory. A mounted
library can opt in by creating `.karaoke-job-shared` at its common root before
starting any clients. Use identical mount paths and one platform on all
clients. Unix mounts use filesystem share locks on separate files and require
compatible filesystem locking. Mixed Windows/Unix access is unsupported.

### Several interrupted runs

If a process exits unexpectedly, the operating system releases its reservations.
Choose **File → Check for interrupted runs…**, run CLI `recovery-list` or call
MCP `list_recovery` to inspect unfinished jobs.
Active and paused jobs, including queued conversions and jobs awaiting an
overwrite decision, stay with their owning clients.

When several saved runs are available, choose one by operation, folder and
recorded progress. A multi-folder conversion can leave several runs. A recipe
appears once with its child conversions. The app checks the selected record
and its saved folders again before acting, so two clients cannot resume or
abandon the same run simultaneously.

- **Recover and resume** or **Recover interrupted item** handles only the
  selected job. Open **Recover…** again to work through the others.
- **Later** leaves all jobs intact. Starting a new write in an affected
  folder brings recovery back up. Independent folders remain available.
- **Needs attention** disables automatic recovery for that job. Keep the
  recovery files for inspection. Other valid jobs remain selectable.
- **Abandon interrupted run…** asks for confirmation for the selected job
  and keeps its recovery files. Completed changes remain in place.

## Automated verification

`WorkflowRecoveryTests` kills actual recipe/tagging child processes between steps,
inside conversion, during flattening and after the first tagged file. It also checks
startup dispatch, Later, saved manual tags, deleted recipe-library entries, altered
outputs, multi-root discovery without the parent index, explicit cancellation, a
rename that happened before its durable receipt, and retention/resumption of a
half-moved pair blocked by a collision. Checkpoint tests exercise temporary and
persistent Windows reader locks.

`RecoveryTests` covers every backup/output move boundary, repeated recovery, interrupted
rollback, changed files, unsafe paths, checkpoint/cleanup interruption, staging,
automatic metadata, saved plans, missing startup indexes, damaged journals, active
leases and the viewmodel's Later/recovery-mode behaviour. A disposable test
process stages a ZIP extraction with and without a second folder queued.
The test verifies that active jobs stay hidden, terminates the worker before
publication and resumes each unfinished job using generated fixtures.

The crash worker is an entry point in the existing test project, not a new project or
application feature. Publication boundary tests reconstruct exact interrupted on-disk
states; they do not claim to simulate physical power loss.
