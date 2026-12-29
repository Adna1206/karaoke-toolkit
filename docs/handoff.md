# Current handoff

2026-12-29 · `feature/accent-colour` · base `b507677` · version 2026.12.2.
The [appearance settings](development/ui-definitions.md) add System
and Custom accents with live preview, contrast-aware controls and the
Avalonia 12.2.0 picker. Includes **Help…** and the earlier **Check for
interrupted runs…** rename, matching messages and guides. No unrelated edits.

Passed `.\scripts\Test.ps1 -NoRestore -Filter 'FullyQualifiedName~KaraokeToolkit.Tests.App.'`
(242 desktop tests) and `git diff --check`. Headless Avalonia verified picker
input, Apply, closing with pending edits and menu rendering. Screenshots
remain in `artifacts/accent-screens/`. Next, check native popup placement
at high DPI and live OS accent changes on Windows.

## Previous preview work

2026-12-29 · `master` directly by request · base `e196a8e` · version 2026.12.2.
All nine [desktop preview screens](user/file-workflow-features.md#selecting-items-in-operation-previews)
use the [shared scan table](development/ui-definitions.md#activity-and-preview-tables).
Rows arrive in 100 ms batches after the first update. Companion lookups now
reuse per-folder listings for gain/key, tagging and explicit alphabetical
selections. Tag scans avoid copying ZIPs and hashing unsupported BIN/CDG files.
No unrelated changes pending.

Windows passed `.\scripts\Test.ps1 -NoRestore` with local access (1,157 tests),
`git diff --check` and local documentation link checks. The sandbox denied
recovery and registry writes. One transient FFprobe failure passed on isolated
and full reruns. A temporary headless Avalonia check verified 10,000 virtualized
rows, a duration update and restoration of the final preview and issues pane.
Next, check responsiveness and scrolling on a large mixed library over SMB.
Native window appearance and network performance remain unverified.

## Previous release context

2026-12-28 · `feature/release-2026-12-2` · local `master` base `55eee4d` · version 2026.12.2.
The feature commit includes the earlier desktop edits. This release preparation
updates the shared version and [changelog](changelogs/2026.12.2.md) since
`v2026.12.1`. No unrelated edits pending.

- [Shared libraries](user/crash-recovery.md#shared-libraries) use UNC paths,
  Windows byte-range reservations and a share-local recovery index. Manual
  desktop recovery checks the selection. CLI and MCP accept folder scopes.
  Mixed storage jobs require the originating machine. Local-only libraries
  retain temporary locks unless explicitly provisioned.
- [Settings maintenance](development/settings-format.md#one-migration-runner-in-core)
  now imports missing Windows recipes and recovery entries once. Lookup no
  longer copies files. The existing options cleanup retains its own ID.
  [Agent guidance](../AGENTS.md) allows pre-release breaking changes.
- [Dialog actions](development/ui-definitions.md) include centred icons, update
  actions and revised footers. [Recipe Builder](user/recipes.md) protects
  unsaved changes. The report shortcut appears only when usable. Headless
  light/dark captures remain in `artifacts/dialog-screens/` and its ZIP.

### Release verification

The feature passed `.\scripts\Test.ps1 -NoRestore`. After the version bump
one worker stalled and was stopped. An isolated rerun passed all 1,150 tests
with `dotnet test KaraokeToolkit.Tests/KaraokeToolkit.Tests.csproj -c Release -m:1 -p:UsedAvaloniaProducts= -p:ArtifactBuildName=ReleaseCheck122 --no-restore --blame-hang-timeout 90s --blame-hang-dump-type none`.
Coverage includes a terminated worker using separate temp
storage, recovery with independent indexes and migration retries. Checked
`git diff --check` and changed documentation links.

Check the [Windows release assets](distribution/publishing.md#sharing-a-windows-test-build)
and [verify on two Windows computers](development/test-structure.md)
using a real SMB share. The tests use a local filesystem. Network disconnects,
physical drives, native scaling, the installed updater and Unix mounts remain
unverified.
