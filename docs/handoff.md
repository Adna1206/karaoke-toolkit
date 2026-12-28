# Current handoff

2026-12-28 · `feature/shared-folder-recovery` · base `master` at `52067ff` · version 2026.12.1.
Changes are uncommitted, including earlier desktop edits carried from
`feature/dialog-actions`. No release prepared.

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

## Windows verification

Ran `.\scripts\Test.ps1 -NoRestore` with local recovery-index access,
`DOTNET_CLI_TELEMETRY_OPTOUT=1` and `DOTNET_CLI_USE_MSBUILD_SERVER=0`.
All 1,150 tests passed, including a terminated worker using separate temp
storage, recovery with independent indexes and migration retries. Checked
`git diff --check` and changed documentation links.

Next, [verify on two Windows computers](development/test-structure.md)
using a real SMB share. The tests use a local filesystem. Network disconnects,
physical drives, native scaling, the installed updater and Unix mounts remain
unverified.
