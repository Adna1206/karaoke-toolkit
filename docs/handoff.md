# Current handoff

2026-12-30 · `feature/github-pages` · base `3a55044` · version 2026.12.3.
Direct publication to `master` approved. The [download page](distribution/publishing.md#download-page)
uses GitHub Releases for Windows downloads, tagged sources and checksums.
No app changes. On the next release, check that the download and source links
advance together.

- `node --check docs/site/release.js` and `git diff --check` passed. A temporary
  Chrome probe checked 21 viewport widths, keyboard access, release assets,
  guide links and fallback behaviour with incomplete uploads, API errors and
  JavaScript disabled. Desktop tests were outside the site change.

## Desktop baseline from #5

[Desktop gain](user/audio-gain.md) defaults to copies beside inputs with
planned dB changes in filenames. [Preview columns](development/ui-definitions.md#activity-and-preview-tables)
resize by dragging. Change Tempo offers video export for tracks outside
CDG timing limits. Exports use saved video preferences, keep originals and
resume from the approved plan. [Item progress](development/activity-messages.md)
uses encoder timestamps, conversion and verification steps, and a smoothed bar.

- `.\scripts\Test.ps1 -NoRestore` passed all 1,189 tests with local Windows
  access, including interrupted MP4, MKV and AVI exports. An earlier run saw
  incomplete FFprobe JSON and a tagging test that cancelled on the first
  intermediate update. The test now cancels after one completed file.
- `git diff --check` passed. Avalonia headless probes verified divider dragging,
  row bindings, timing columns, destination sizing and progress interpolation
  and reset. Temporary probes and failed-run fixtures were removed.
- Next, verify native high-DPI previews and visually review lyric sync on
  dense CDG material. Clean installation and physical disc reading remain
  unverified.
