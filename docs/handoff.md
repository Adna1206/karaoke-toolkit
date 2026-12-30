# Current handoff

2026-12-30 · `fix/title-bar-icon` · base `c524514` · version 2026.12.3.
The main window and dialog title bars use high-quality icon scaling.
A temporary Avalonia/Skia probe reproduced jagged edges
and verified smoother rendering at seven sizes from 16 to 40px.

- `dotnet build KaraokeToolkit.App/KaraokeToolkit.App.csproj --no-restore -c Release -p:UseSharedCompilation=false`
  and `git diff --check` passed. `./scripts/Test.ps1 -NoRestore -Filter 'FullyQualifiedName~AppearanceTests'`
  passed all 25 tests with local Windows access. Temporary probe removed.
- Next, check both title bars on Windows at native and fractional scaling.

## Icon baseline

The desktop ICO, shared PNG, [download page](distribution/publishing.md#download-page)
header and favicon use the Fluent microphone and disc with a transparent centre.
The README and packaging share the desktop PNG. The hero illustration is unchanged.

- `dotnet build KaraokeToolkit.App/KaraokeToolkit.App.csproj --no-restore -c Release`
  passed with SDK 11 targeting .NET 10. Verified all seven ICO images in the EXE
  and the 1024px PNG in the app DLL. Removed temporary rendering files.
- Verified the 128px header icon and 48px favicon against their ICO frames,
  including centre transparency. `git diff --check` passed.
- Next, check the installed shortcut and taskbar on Windows at different scales.
- On the next release, check that the download and source links advance together.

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
