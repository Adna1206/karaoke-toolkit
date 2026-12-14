# Current handoff

2026-12-14 · `feature/pr-checks-todo` · base `ee6f8ea` · version 2026.12.1.

## Branch workflow

The [branch workflow](CONTRIBUTING.md#branch-workflow) is on `master`.
This branch adds a [backlog item](todo.md) for connector access, Windows
tests on pull requests and automatic remote branch cleanup. The connector
returned 403 on the previous PR attempt. The cause remains unverified.
Workflow files and GitHub settings are unchanged.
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
