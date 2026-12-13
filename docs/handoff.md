# Current handoff

2026-12-14 · `feature/branch-workflow` · base `c1fd298` · version 2026.12.1.

## Branch workflow

This documentation change records the approved
[branch workflow](CONTRIBUTING.md#branch-workflow) and
[release timing](distribution/versioning.md). Start the next change on a
fresh branch from the updated `master`.
`git diff --check` and local Markdown link and heading checks passed.

## Shared desktop fields

Commit `c1fd298` on `master` added [shared form controls](development/ui-definitions.md#shared-form-fields)
to Settings, integrations, recipe step settings, disc ripping and eight operation
previews. The new fields share captions, notes, hover help and accessible names.
Gain and tempo share the output folder picker. Recipe changes are confined to
the view. The recipe-specific overwrite choices, processing, defaults and saved
keys are unchanged. No release bump or shipped dependency change.

## Windows verification for `c1fd298`

- `dotnet build --disable-build-servers KaraokeToolkit.Tests/KaraokeToolkit.Tests.csproj -c Release --no-restore -m:1 -p:UsedAvaloniaProducts= -p:ArtifactBuildName=StandaloneTests` succeeded with zero warnings and errors.
- `KaraokeToolkit.Tests.exe -parallelMode none -noColor -longRunning 30`
  passed all 1,062 tests locally, including two new field tests. The sandbox
  denied fixture moves and recovery writes. One earlier local run stalled
  during an AAC tempo test and required a restart.
- Local Markdown link checks and `git diff --check` passed.
- An isolated Avalonia.Headless 12.2.0 and Skia check under ignored
  `artifacts/checks/forms` rendered Settings, a BIN-to-ZIP recipe step and
  all eight preview forms. Also checked disc output layout without a drive,
  the MCP read-only default, two-way edits, keyboard toggling, accessible names,
  help and output folder reset. No live desktop or screen-reader verification.

## Next checks

Review keyboard navigation and screen-reader announcements in the Windows app.
The [2026.12.1 release](changelogs/2026.12.1.md) still needs an installed upgrade
check from the previous prerelease. See the [backlog](todo.md).
