# Current handoff

2026-12-28 · `feature/shared-button-icons` · base `master` at `51ce0c1` · version 2026.12.1.
This change includes the desktop updates below, their tests and documentation.

- [Button actions](development/ui-definitions.md#button-icons-and-processing-colours)
  pair visible labels and vector icons in XAML and code-built dialogs.
  All nine [previews](development/app-structure.md) share Back and confirmation
  controls. The previews and disc drive picker use one Refresh button with a
  two-arrow icon. Each feature still owns its commands and navigation checks.
- [Processing](user/file-workflow-features.md#pause-and-resume) uses themed green
  controls, progress and status. The footer distinguishes running, paused and
  successful work with play, pause and check symbols. The main bars turn amber
  on acknowledged pause and grey on stop, warnings or failure.
- **Stop operation** in overwrite review keeps completed work.
  [Disc capture](user/disc-ripping.md) uses **Cancel scan** during detection
  and **Stop** during ripping. Core processing and saved data are unchanged.

## Windows verification

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
.\scripts\Test.ps1 -NoRestore
git diff --check
```

All 1,136 tests passed with local recovery-index access (SDK 11 targeting
.NET 10). Checked the diff and local documentation links. Headless Avalonia
rendered light and dark themes, nine previews, settings, reports, recipes,
overwrite and recovery prompts, and simulated drive states. Checked accessible
names, ZIP Back and submission, Move/Copy and tree expansion changes, and
96-DIP footer bars. Exercised Refresh on all ten screens. Space picked up
a new ZIP and rescanned a simulated drive. Removed temporary probes and
kept the screenshots in `artifacts/buttons/`, including `preview.png` and
`preview-dark.png`.

Next, check native display scaling on Windows. Physical drives and other
platforms remain unverified.
