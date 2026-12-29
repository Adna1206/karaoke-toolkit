# Current handoff

2026-12-30 · `feature/release-2026-12-3` · base `087b1ab` · version 2026.12.3.
Home merged in #3. Release preparation updates the shared version and
[changelog](changelogs/2026.12.3.md) since `v2026.12.2`.

[Home](user/file-workflow-features.md) now includes grouped navigation,
search, selection review and saved recipes in Quick access. Shared
[desktop styles](development/ui-definitions.md) cover typography, selection,
scroll insets, field icons and popup backgrounds. Window Acrylic preferences
load as Automatic. The icon refresh remains deferred. The requested merge
includes the existing copyright and backlog edits.

- `.\scripts\Test.ps1 -NoRestore` passed all 1,183 tests with local registry
  access. Release App build and `git diff --check` passed.
- Headless checks covered keyboard focus, editing the selection, scrolling,
  minimum sizes and theme changes. Native Windows probes checked popup
  effects and the composited Home colours under Solid, Mica and Automatic.
- Native high-DPI layouts, clean installation, installed updates and physical
  disc reading remain unverified. Next, verify the Windows x64 installer
  and in-app update on a clean machine.
