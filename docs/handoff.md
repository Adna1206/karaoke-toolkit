# Current handoff

2026-12-05 · `master` · implementation `7669284` · version 2026.11.19.
The latest packaged prerelease is `v2026.11.19` at `1c2a491`. The current
branch adds audio and file workflows after that tag. [Release history](changelogs/README.md)

## Changes since the prerelease

- **Audio Tools** includes desktop tempo changes for Audio+G and MP4/AVI.
  Change Audio Key also accepts MP4/AVI through desktop, CLI and MCP. Desktop
  key and tempo changes default to each input's folder, support a shared
  destination, and can recover interrupted original removal. [Audio Tools](user/audio-gain.md) · [Recovery](user/crash-recovery.md)
- **File workflows** include Disc ID grouping, the combined Track ID
  separator operation, and ZIP member renaming in supported workflows.
  Desktop grouping previews support several input folders. CLI and MCP
  exposure is documented beside the shared operation contracts. [File workflows](user/file-workflow-features.md) · [Operation contracts](development/operations.md)

## Verification and next checks

- The December 5 Windows Release build used .NET SDK 10.0.404 with
  `--no-restore -m:1 -p:UsedAvaloniaProducts= -p:ArtifactBuildName=StandaloneTests`
  and produced zero warnings or errors. The built xUnit runner passed 96
  focused key, tempo, transaction and workflow recovery cases. This covered
  custom destinations, interrupted original removal and changed outputs.
- The December 5 documentation pass refreshed the README, feature guides,
  this handoff and desktop tempo descriptions. All 277 local Markdown links
  and anchors passed, along with `git diff --check`. The Release build had
  zero warnings and both `OperationSectionTests` passed.
- The README follow-up used GitHub's `create-readme` skill. All 30 local README
  references passed, and the built CLI successfully listed operations.
- The README centers the logo, title and description above language, build
  target, release, Windows tests, and licence badges. The live release badge
  returned `v2026.11.19`.
- Before committing, the Windows Release test runner passed 141 focused tempo,
  key, grouping, catalogue and transaction cases. The staged diff check passed.
- Tempo preview changes put blocked and skipped tracks in a
  resizable **Skipped items** panel. The optional Max Early and Max Late columns
  start hidden. Shared table labels are vertically centred, and the tempo
  headers and rows use the same selection column width. The Windows Release
  build succeeded with zero warnings. The xUnit runner passed 56 cases with
  `-class '*Tempo*' -class '*AudioGainViewModelTests' -class '*SelectableOperationPreviewTests'
  -class '*OperationSectionTests' -class '*GuiWorkflowTests' -parallelMode none
  -longRunning 20 -noColor`.
- On December 6, Audio Tools and tagging adopted **Apply Changes**. The Audio+G
  settings explain the individual catch-up checkboxes. The Windows Release
  build passed with zero warnings. The xUnit runner passed 54 cases with
  `-class '*Tempo*' -class '*AudioGainViewModelTests' -class '*SelectableOperationPreviewTests'
  -class '*OperationSectionTests' -class '*TaggingViewModelTests' -parallelMode none
  -longRunning 20 -noColor`.
- Verify live desktop use and separate-volume original removal. Check Audio+G
  exports in representative karaoke players and verify a two-version Windows
  update from an installed build. [Backlog](todo.md)
