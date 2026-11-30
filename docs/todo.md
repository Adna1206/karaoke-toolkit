# Planned features

- [ ] **Undo Last Move or Rename** — keep one durable undo record across
  restarts for flattening, alphabetical organization, track grouping moves,
  and filename renames. Preview the reversal, verify affected paths and file
  contents, and refuse to overwrite files created or changed since the run.
  For a partially successful batch, reverse only completed changes. Defer
  redo, longer history, and undo for conversions, tagging, and whole recipes.

- [ ] **Benchmark file-operation startup on a production library** — compare
  **Before the batch starts** and **When each item starts** using the same
  inputs and verification mode. Measure time to the first item and total runtime
  for track grouping moves and copies, alphabetical grouping, flattening, and
  pattern-based renaming. Both check timings and append-only checkpoints are
  implemented. The initial synthetic benchmarks are recorded in the
  [handoff](handoff.md#same-volume-move-performance). See
  [recovery settings](user/crash-recovery.md#recovery-settings) for how the two
  timings detect changes to files waiting to be processed.

- [ ] **Reorder Favourites** — let users drag operations and recipes into their
  preferred order or use keyboard-accessible **Move up** and **Move down**
  actions. Save the order across launches. Offer **Reset order** in the list's
  context menu, including on empty space, and in the Favourites heading menu.
  Reset restores the default order while keeping every item favourited.

- [ ] **Open multiple files from Windows Explorer** — make **Open in Karaoke
  Toolkit** accept the full Explorer selection and load it in one window.
  Use a shell handler that receives the selection as a batch. Preserve per-user
  registration, existing single-item and folder-background commands, and default
  file associations. Verify with multiple ZIPs, including paths with spaces.
  See [Windows Explorer integration](user/file-workflow-features.md#windows-explorer).

- [ ] **Change Tempo for Audio+G** — add a companion to
  [Change Audio Key](user/audio-gain.md#change-audio-key) under Audio Tools.
  Accept loose audio/CDG pairs and single-track karaoke ZIPs. Apply FFmpeg
  `atempo` to change speed while preserving pitch. Keep the source audio codec
  and container where the bundled runtime can re-encode them. Show any
  explicitly chosen fallback format in the preview before encoding.

  1. **Plan the CDG schedule before encoding.** Scale command times by the
     inverse of the requested tempo. Keep drawing commands intact and in
     order. CDG plays at 300 24-byte packets per second. Within the scaled
     CDG duration, assign each command the earliest free slot in its allowed
     timing window. A missed window proves that no order-preserving schedule
     fits at that tolerance. Fill unassigned slots with blank timing packets.
  2. **Preview the timing impact.** Compute the smallest worst-case command
     shift per track. Show it alongside the input and output formats and paths.
     Validate a sync tolerance with representative tracks and lyric playback
     before choosing the default. Block that track if the requested tempo
     exceeds the tolerance, explain why, and let the user choose a smaller
     speed increase.
  3. **Stage, verify, and publish together.** Recheck approved inputs and
     conflicts before applying. Verify the decoded audio duration against the
     requested tempo and check the CDG schedule against the output timeline,
     accounting for the original audio-to-graphics offset. Publish a new pair
     or rebuilt ZIP through recoverable file transactions. Keep the source
     files and leave both output members unpublished when a track fails.
  4. **Verify the operation.** Cover speedups and slowdowns, sparse and dense
     command runs, impossible schedules, timing quantization, codec retention,
     ZIPs, cancellation, and interrupted publication. Check representative
     exports in ordinary CDG players. Decide CLI, MCP, and recipe exposure
     explicitly when wiring the operation.

- [ ] **Stem extraction** — separate a song locally into vocal and instrumental
  WAV files for lyric timing and backing tracks. Preserve the original audio
  and show progress with cancellation. Offer one model as an optional in-app
  download with its size shown upfront. Verify the download and reuse the
  installed model offline. Evaluate model redistribution terms, CPU runtime,
  separation quality and output timing before choosing a model.

- [ ] **Improve Clean Up Filenames** — let users choose which cleanup rules
  to apply and how characters are replaced. For example, allow underscores
  (`_`) to become spaces or apostrophes (`'`).

- [ ] **Tag to Name** — rename karaoke files using their existing metadata
  tags, such as artist and title.

- [ ] **Revamp the entire Settings menu** — revisit navigation/categories, grouping,
  labels, spacing and help across every tab as one coherent design. Reduce persistent
  explanatory text, use progressive disclosure for advanced features, and keep
  controls beside the content they affect. Include CLI integration: place shell
  selection within the relevant command/example/setup section rather than as a
  disconnected shared control. Review keyboard navigation, accessibility, small-window
  layouts and consistency of Apply/OK/Cancel versus immediate actions. Preserve
  existing preferences and processing behaviour. Resume the broader redesign
  when requested.

- [ ] **Linux and Apple Silicon dependency sources** — finish collecting the
  required sources, recipes and patches for the pinned FFmpeg runtime packages
  before distributing binaries for those platforms. See
  [distribution licensing](distribution/distribution-licensing.md#remaining-ffmpeg-work).

- [ ] **Smaller Windows FFmpeg build (optional)** — compare a custom LGPL build
  configured for Toolkit's required codecs, filters and formats with the pinned
  Conda-forge LGPL runtime. Measure package size and verify conversion workflows
  before considering a replacement. See the
  [Windows replacement build scope](distribution/distribution-licensing.md#windows-replacement-build-scope).

- [ ] **Verify in-app Velopack updates** — test downloading and applying a newer
  GitHub release from an installed build. Check that updates are blocked during
  file operations and that settings, recipes and recovery data survive restart.
  See [updates](distribution/updates.md).

- [ ] **Programmatic tool calling and long-running MCP jobs** — test client-side
  composition of existing typed tools and compare it with a single `run_recipe`
  call for a fixed workflow. Separately prototype opt-in task handles for long
  batches and recipes using the official [.NET Tasks extension](https://csharp.sdk.modelcontextprotocol.io/v2/concepts/tasks/tasks.html).
  Verify client support, polling, cancellation, final reports, stdio disconnects,
  and the fallback to ordinary calls with progress. Preserve per-call write
  confirmation and Core recovery journals. Keep the server client-launched
  and local and keep program execution on the client side.

- [ ] **macOS packaging via GitHub Actions** — consider macOS runners to publish
  Apple Silicon builds and run Velopack's macOS packaging tools, with
  downloadable workflow artifacts. Review native dependency availability and
  redistribution requirements, test on macOS, and plan signing/notarization before
  public distribution. Local Windows development should not require a physical Mac.

- [ ] **GitHub CI and release automation** — extend the existing
  [CLI platform workflow](../.github/workflows/cli-platforms.yml) with broader
  checks as needed. Automate the [GitHub Releases workflow](distribution/publishing.md)
  using the pinned tools and existing scripts. Verify tagged versions and retain
  test reports and build artifacts. Include the installers, update feeds,
  third-party source archives and checksums. Review signing and upload
  credential handling.

- [ ] **Windows MSI installer** — extend `scripts/Publish.ps1` to generate an MSI
  through Velopack's WiX integration (`vpk pack --msi`) alongside the existing
  one-click Setup EXE and portable ZIP. Configure installation scope and setup
  pages, and test installation, upgrades and removal while preserving settings,
  recipes and recovery data. See [Velopack installers](https://docs.velopack.io/packaging/installer).

- [ ] **Recipe script steps** — add optional PowerShell/CMD steps with defined
  input/output paths, platform requirements, captured output, cancellation and
  explicit trust for imported scripts. Run without requesting elevation; lack
  of admin rights does not restrict access to the user's own files.

- [ ] **Modern karaoke graphics re-rendering** — investigate extracting or recognising
  CD+G lyrics and highlight timing to draw modern fonts, backgrounds and animations.
  This requires a separate renderer and accuracy checks; the current optional graphics
  smoothing only interpolates the original pixels and does not reconstruct lyrics.

- [ ] **Extend desktop processing previews** — show selected source groups,
  planned outputs, existing-file conflicts and originals scheduled for deletion
  for more conversion and file-management workflows. Reuse the shared layout
  used by alphabetical grouping, track grouping, filename renaming and the audio
  gain and key tools. Use [CLI dry runs](user/cli.md#recipes-previews-and-quarantine)
  as a reference for conversion output planning.

- [ ] **Optional preview for Repack ZIP for Compatibility** — reuse the shared
  desktop preview layout and keep direct repacking available. Show which ZIPs
  will be replaced, which will produce a `(repacked)` copy, and any destination
  conflicts. Add a per-run **Match audio and CDG names to the ZIP** option, off
  by default. With it enabled, read only ZIP directory metadata in the preview
  and show the proposed member paths. For a ZIP with exactly one audio file and
  one CDG, give both members the original ZIP's base name, retaining their
  extensions and internal folders. Leave extra entries alone. Repack archives
  with ambiguous or incomplete pairs using their existing names and report a
  warning in the activity log. Defer decompression and payload verification to
  the repack run. See [Repack ZIP for Compatibility](user/file-workflow-features.md#repack-zip-for-compatibility).
