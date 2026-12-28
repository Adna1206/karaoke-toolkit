# Current handoff

2026-12-28 · `feature/pause-resume` · base `2b9285f` · version 2026.12.1.
The four local topic branches shared this base. Their work is consolidated
on `feature/pause-resume` for integration into `master`.

- [Desktop processing](user/file-workflow-features.md#pause-and-resume) uses
  [shared progress controls](development/app-structure.md) for regular runs,
  retries, recipes and recovery. **Resume** withdraws a pending pause or
  continues a paused run. Both bars turn amber at a safe point, and elapsed
  time and estimates exclude the pause. **Stop** keeps completed changes.
  Previews, disc capture and quarantine use separate controls.
- [Folder reservations](user/crash-recovery.md#multiple-windows) in Core now
  coordinate the desktop, CLI and MCP. Overlapping inputs and destinations
  block the second start, including plans and validation. The desktop keeps
  its reservation through preview, pauses and overwrite review. A recipe
  holds its folders through all steps. Clients must share a local temporary
  lock directory. Separate computers and other programs are outside its scope.
- **File → Recover interrupted runs…** lists jobs independently, disables
  unsafe resumes and rechecks the selected record and saved folders. The CLI
  and MCP use the same recovery reservation. Conversion batches retain journal
  locks for queued folders and restored recipe steps.
- [Repack ZIP](user/file-workflow-features.md#repack-zip) has a member preview,
  replace and copy options, preferences and recipe support.
  `zip.rename-repack-members` defaults on for new settings. Saved steps and
  journals without the flag keep the old naming behavior.
- Windows caption buttons match the 36-DIP main title bar. Dialogs keep
  30 DIP. [Editable dropdowns](development/ui-definitions.md#shared-form-fields)
  use centered text and symmetric padding.
- [Agent guidance](../AGENTS.md) covers shared folder reservations and
  [artifact cleanup](distribution/artifacts.md#cleanup-after-a-task) before handoff.

## Windows verification

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
.\scripts\Test.ps1 -NoRestore
git diff --cached --check
```

The integration run passed all 1,132 tests with local recovery-index access
and no skips (.NET 10). The staged diff passed the whitespace check.
Real CLI and stdio MCP child processes checked cross-process
conflicts and retry after release. A paused desktop recovery blocked both
adapters from resuming its job while MCP completed an independent recovery.
Other tests covered cancellation, saved destinations, damaged records and
process termination with another conversion queued. An earlier Windows
settings replacement failure and an FFprobe stall did not recur.

Headless Avalonia verified the overlap warning, retry after release, light and
dark recovery dialogs, same-folder selection and scrolling through 24 jobs.
Earlier checks covered pause controls, both ZIP previews and 24 repacked ZIPs.
Checked the diff and local documentation links.
After `.\scripts\Clean-Artifacts.ps1 -WhatIf` and `.\scripts\Clean-Artifacts.ps1`,
removed verified temporary builds, probes, fixtures and superseded reports.
Kept screenshots in `artifacts/overlap/`, `artifacts/pause/` and
`artifacts/highlight/`, the latest passing TRX and the runtime cache.

Next optional check is native Windows layout at fractional display scaling.
Other platforms and physical disc hardware remain unverified.
