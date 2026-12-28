# Operation identities and requests

Built-in operation identities live in `KaraokeToolkit.Core/Execution`. The catalogue
covers conversions, validation, tagging/previews, organization, flattening,
restoration, disc reading and deferred actions. App, CLI and recipe adapters use
the same `OperationId` enum rather than declaring independent identities.

| Type | Responsibility |
| --- | --- |
| `Execution/OperationId` | Named identities for built-in operations |
| `Execution/OperationCatalog` | Purpose, conversion routing, folder requirements, unattended support and availability |
| `Execution/OperationCapabilities` | Shared capability queries over the catalogue |
| `Execution/OperationRequest` | General invocation: typed operation identity, inputs and per-run options |
| `Execution/OperationExecutionService` | Unattended adapters to the existing engines |
| `Conversion/ConversionRequest` | Conversion-specific Action/Folder/Options request and validation |
| `ConversionOptions`, `ConversionResult`, `ConversionProgress` | Existing processing contracts, retained in Conversion |

Use the shared [folder reservations](../user/crash-recovery.md#multiple-windows)
at operation boundaries. `OperationExecutionService` and `OperationPlanner`
own unattended reservations. Desktop previews obtain them from Core before
inspection, adding any newly approved output folder before execution. Nested
planning, grouping and recovery reuse the caller's reservation. Keep the
reservation alive across all recipe steps, conflict reviews and pauses, and
dispose it on completion, cancellation or failure. Discovery alone does not
claim an interrupted job.

App owns desktop labels and input-picker behaviour. `OperationCommandNames`
defines the preferred invocation names shared by CLI and MCP. Use the desktop
terminology when choosing these names. CLI and MCP requests use the shared
invocation names. Recipes, recovery journals and reports use `OperationId`
names. CLI's `CliOperationCatalog` explicitly includes or excludes each operation.
MCP has its own explicit `McpOperationCatalog` over these identities, with the same
CS8509 compiler guard. Its decisions also apply to recipe/recovery calls. See [MCP](../user/mcp.md).

## Shared processing settings

Register shared settings in Core's `SharedSettingCatalog` with a stable ID,
typed default, validator and explicit CLI and MCP access. Persist the ID in
the `Processing` section of `settings.xml` through `SettingsXml`.
The settings commands and tools use the registry for discovery and persistence.
Desktop presentation preferences stay in App. Resolve the processing profile
when building a request so overrides, portable recipe snapshots and saved
recovery journals retain their established scope.

See [settings format and migrations](settings-format.md) for the profile
format and the rules for changing it.

Bundle release migrations in
[`settings-migrations.json`](../../KaraokeToolkit.Core/Settings/settings-migrations.json).
Entries apply in file order. Keep shipped IDs and values in later releases so
profiles can skip releases safely. Give any new enforcement a new ID. Core
saves edits and applied IDs together in the profile's atomic write. Desktop
commits pending entries at startup. CLI and MCP reads apply them in memory,
and an explicit settings write commits them for the shared profile. A new
profile starts with built-in defaults and records value migration IDs on its
first write. Importing missing Windows recipes and recovery entries and
removing the obsolete options file run after the new profile exists.
Each maintenance action records its own ID when it succeeds.

## Adding an operation

1. Add a new `OperationId`; persist its name, never its numeric value.
2. Add its shared requirements and capabilities to `OperationCatalog`.
3. Explicitly expose or exclude it in both `CliOperationCatalog` and `McpOperationCatalog`.
4. Add the engine route and relevant interface metadata/setting validation.
   Recipe support is an independent choice in `RecipeOperations`.
5. Extend the relevant contracts and adapter tests.

Core, CLI and MCP catalogues use exhaustive enum switches. Their projects
treat **CS8509 as an error**, so adding an enum entry without accounting for it fails
compilation. There is intentionally no catch-all that could hide a new named entry.
Only the unnamed-numeric-value warning CS8524 is suppressed locally; public lookup
rejects undefined numbers before entering the switches. Do not replace explicit
CLI registrations with generated names or automatically expose new Core operations.

Tests also check registration completeness, unique command names, exclusion reasons,
unattended capability compatibility and shared App/recipe identities.

## Group by Track ID

`GroupByTrackId` uses `OperationRequest.Grouping` and `OutputFolder`. Desktop,
CLI and MCP share the planner. Desktop rechecks the approved plan before
applying. CLI and MCP use the same options and require an explicit output path.
The operation is directly available in all three interfaces. Recipe steps do
not currently include it. See [Group by Track ID](../user/track-grouping.md).

## Group by Disc ID

`GroupByDiscId` uses the desktop preview with a typed `DiscGroupingRequest` and
approved `DiscGroupingPlan`. The move plan saves final paths and any ZIP member
mappings. Desktop, CLI and MCP call the same plan and apply service. CLI and
MCP expose its options as `OperationRequest.DiscGrouping`. See
[Group by Disc ID](../user/file-workflow-features.md#group-by-disc-id).

## Normalize Audio Gain

`NormalizeAudioGain` uses `OperationRequest.AudioGain` and an existing
`OutputFolder`. Desktop, CLI and MCP use the Core measurement and publication
service. Desktop applies the measured preview. CLI dry runs and MCP planning
return typed gain rows. Execution uses a workflow checkpoint and a destination
file transaction. Recipe steps do not include this operation.
See [Normalize Audio Gain](../user/audio-gain.md).

## Key and tempo changes

`ChangeAudioKey` uses `OperationRequest.AudioKey` and shares the measured
preview layout, loose audio and ZIP support, and recovery workflow. It also
accepts MP4 and AVI with one audio stream. CLI and MCP requests use an explicit
`OutputFolder` and preserve originals when starting a new run.
See [Change Audio Key](../user/audio-gain.md#change-audio-key).

`ChangeAudioTempo` identifies the desktop **Change Tempo** operation. One
approved plan can include loose Audio+G pairs, karaoke ZIPs, MP4s and AVIs.
Each row carries its CDG schedule details or its video timing. The desktop
resolves existing `ChangeVideoTempo` favourites and recovery jobs to the same
entry. Video-only checkpoints retain their original identity. Both IDs are
excluded from CLI, MCP and recipes. See [Change Tempo](../user/audio-gain.md#change-tempo).

Desktop key and tempo plans save final output paths and the approved
`DeleteOriginals` choice. Each output defaults to its input directory. For a
different destination, the workflow records the verified outputs before a
transaction in the source folder removes the originals. Recovery rechecks
the output fingerprints before resuming source removal.

## Clean Up Filenames

Desktop, explicit file inputs and configured standalone requests share the
approved filename plan and move recovery. `ConversionOptions.FilenameCleanup`
holds the [cleanup rules](../user/file-workflow-features.md#clean-up-filenames).
Its absence preserves legacy unattended folder cleanup. Recipes keep the
folder conversion contract, including conflict checks and transactional staging.
Use `OperationPlanner.PlanRecipeStepAsync` for the first recipe step.

## Change Track ID Separator

`ChangeTrackIdSeparator` shares the desktop filename preview and approved
move plan. The CLI, MCP and recipes retain folder scope and use
`ConversionOptions.TrackIdSeparator` and `RenameTrackIdZipMembers` for the
combined operation. See [Change Track ID Separator](../user/file-workflow-features.md#change-track-id-separator).

## Rename by Filename Pattern

`RenameByPattern` uses a typed `FilenameRenameRequest` and an approved
`FilenameRenamePlan`. The desktop preview and publication use Core to validate
ZIP member mappings when the per-run option is enabled. The file-move journal
saves the approved path mappings and the owning group records a completion
receipt before discarding the ZIP transaction's backups. Desktop, CLI and MCP
share the plan and apply code. Unattended requests use `OperationRequest.FilenameRename`.
See [Rename by Filename Pattern](../user/file-workflow-features.md#rename-by-filename-pattern).

## Group by Alphabet

Desktop presents one **Group by Alphabet** entry with a scope choice. Core
rechecks the approved `AlphabeticalGroupingPlan` before saving the move
checkpoint. Unattended dry runs turn the same plan into report entries. The
`OrganizeFiles` and `OrganizeFolders` identities continue to describe the
separate scopes. CLI and MCP use `group-by-alphabet-files` and
`group-by-alphabet-folders`. File grouping accepts
`OperationRequest.AlphabeticalTrackIdSeparator`.

## Flatten Folders

Desktop presents one **Flatten Folders** entry. It plans the chosen positive
depth or all levels before applying, and saves only the approved moves and
eligible empty-folder cleanup. Fixed depths above one and the all-levels mode
use `FlattenAllLayers` in recovery because the saved plan contains the final
paths. CLI and MCP use `flatten-folders` with `OperationRequest.FlattenLevels`.
The fixed-scope `FlattenOneLayer` and `FlattenAllLayers` recipe identities
keep their existing scopes. MCP permits `FlattenAllLayers` in recipes and
recovery without registering a second standalone command.

## Persistence and disc ripping

Operation JSON uses names such as `ZipToAudioG`, including nested retry requests.
Numeric tokens and numeric strings are rejected. Enum values and ordering are
internal details, so inserting/reordering members cannot reinterpret saved operations.
Renaming a persisted name is a schema change and needs an explicit decision.
Run and workflow checkpoints use format version 2 with named enum fields (including
status and overwrite policy). Old pre-production journals are rejected without
migration. Reports already use readable operation/status strings.

`DiscRip` is the single physical-disc operation, with BIN, Audio+G or ZIP selected
through `RipFormat`. Duplicate CDG output-mode identities and the duplicate cleanup
identity have been removed. Hardware-unverified status applies to physical capture;
ordinary Audio+G/BIN/ZIP conversion uses the tested processing engines.
See [disc ripping](../user/disc-ripping.md).

App metadata and recipe registrations derive built-in IDs from the enum's names.
Recipe step `OperationId` fields remain strings. User-created recipe instances use
`Recipe:<GUID>` IDs rather than compile-time enum entries. This pre-production
cleanup does not migrate earlier underscored IDs. CLI recipes use the saved definition/settings through Core's recipe runner; dedicated disc commands use typed disc requests.
