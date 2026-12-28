# Current handoff

2026-12-29 · `master` directly by request · base `8a975c3` · version 2026.12.2.
[Key and gain previews](user/audio-gain.md) show measurements incrementally.
Key scans now use decoded sample count and signal detection for loose audio
and ZIPs. Zero shift keeps measured tracks visible without enabling Apply.
No unrelated edits pending.

Windows passed `.\scripts\Test.ps1 -NoRestore -Filter 'FullyQualifiedName~AudioGain|FullyQualifiedName~AudioKey|FullyQualifiedName~VideoKey'`
(36), `git diff --check` and local link checks. Median FFmpeg filter time on
180 seconds of synthetic stereo noise fell from 3.36 to 0.31 seconds across
three runs each. Next, verify live row rendering and end-to-end scan time
on a large mixed library, including a network share.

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
