# Current handoff

2026-12-30 · `fix/audio-gain-preview` · base `21bf9cb` · version 2026.12.3.
This change targets `master` and keeps the release version unchanged.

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
