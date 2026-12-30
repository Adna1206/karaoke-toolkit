# Planned features

- [ ] **Automate pull request checks and cleanup** — verify that the GitHub
  connector can open a pull request for this repository. Run the full
  [Windows test suite](../.github/workflows/windows-tests.yml) on pull requests
  targeting `master`, keeping manual runs and pushes to `master` covered.
  Review the changes and test results before merging. Enable automatic
  deletion of merged remote branches and follow the
  [branch workflow](CONTRIBUTING.md#branch-workflow) for local cleanup.

- [ ] **Undo Last Move or Rename** — keep one durable undo record across
  restarts for flattening, alphabetical organization, track grouping moves,
  and filename renames. Preview the reversal, verify affected paths and file
  contents, and refuse to overwrite files created or changed since the run.
  For a partially successful batch, reverse only completed changes. Defer
  redo, longer history, and undo for conversions, tagging, and whole recipes.

- [ ] **Reorder Favourites** — let users drag operations and recipes into their
  preferred order or use keyboard-accessible **Move up** and **Move down**
  actions. Save the order across launches. Offer **Reset order** in the list's
  context menu, including on empty space, and in the Favourites heading menu.
  Reset restores the default order while keeping every item favourited.

- [ ] **Consider the website gradient for “Toolkit”** — try the cyan-to-purple
  gradient from the [download page](index.html) on “Toolkit” in a larger About
  window heading and in installer artwork. Revisit it for a welcome screen or
  empty state if we introduce one. Keep title bar text monochrome so the app
  icon stands out beside the menus.

- [ ] **Open multiple files from Windows Explorer** — make **Open in Karaoke
  Toolkit** accept the full Explorer selection and load it in one window.
  Use a shell handler that receives the selection as a batch. Preserve per-user
  registration, existing single-item and folder-background commands, and default
  file associations. Verify with multiple ZIPs, including paths with spaces.
  See [Windows Explorer integration](user/file-workflow-features.md#windows-explorer).

- [ ] **Stem extraction** — separate a song locally into vocal and instrumental
  WAV files for lyric timing and backing tracks. Preserve the original audio
  and show progress with cancellation. Offer one model as an optional in-app
  download with its size shown upfront. Verify the download and reuse the
  installed model offline. Evaluate model redistribution terms, CPU runtime,
  separation quality and output timing before choosing a model.

- [ ] **Linux and Apple Silicon dependency sources** — finish collecting the
  required sources, recipes and patches for the pinned FFmpeg runtime packages
  before distributing binaries for those platforms. See
  [distribution licensing](distribution/distribution-licensing.md#remaining-ffmpeg-work).

- [ ] **Programmatic tool calling and long-running MCP jobs** — test client-side
  composition of existing typed tools and compare it with a single `run_recipe`
  call for a fixed workflow. Separately prototype opt-in task handles for long
  batches and recipes using the official [.NET Tasks extension](https://csharp.sdk.modelcontextprotocol.io/v2/concepts/tasks/tasks.html).
  Verify client support, polling, cancellation, final reports, stdio disconnects,
  and the fallback to ordinary calls with progress. Preserve per-call write
  confirmation and Core recovery journals. Keep the server client-launched
  and local and keep program execution on the client side.

- [ ] **Apple Silicon distribution** — verify the unsigned installer from the
  [manual package workflow](distribution/publishing.md#building-packages-in-github-actions)
  on macOS. Review native dependency and redistribution requirements, then add
  Developer ID signing and notarization before public distribution.

- [ ] **GitHub release automation** — automate the
  [GitHub Releases workflow](distribution/publishing.md)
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