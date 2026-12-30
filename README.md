<h1 align="center">
  <img src="KaraokeToolkit.App/Assets/karaoke-toolkit.png" alt="" width="80"><br>
  Karaoke Toolkit
</h1>

<p align="center">
  <strong>Desktop tools for karaoke files and folders.</strong><br>
  <a href="https://adna1206.github.io/karaoke-toolkit/">Download Karaoke Toolkit for Windows</a><br>
  Convert audio/CDG pairs, karaoke ZIPs, and BIN tracks.<br>
  Adjust key and tempo, edit tags, and organise your karaoke library.
</p>

<div align="center">

[![Language: C#](https://img.shields.io/badge/language-C%23-512BD4)](docs/development/core-structure.md)
[![Build targets: Windows x64, Linux x64, and macOS arm64](https://img.shields.io/badge/builds-Windows%20x64%20%C2%B7%20Linux%20x64%20%C2%B7%20macOS%20arm64-blue)](docs/distribution/publishing.md)
[![GitHub release](https://img.shields.io/github/v/release/Adna1206/karaoke-toolkit?include_prereleases&label=release)](https://github.com/Adna1206/karaoke-toolkit/releases)
[![Windows tests](https://img.shields.io/github/actions/workflow/status/Adna1206/karaoke-toolkit/windows-tests.yml?branch=master&label=Windows%20tests)](https://github.com/Adna1206/karaoke-toolkit/actions/workflows/windows-tests.yml?query=branch%3Amaster)
[![GPL-3.0-or-later licence](https://img.shields.io/badge/licence-GPL--3.0--or--later-blue)](NOTICE.txt)

</div>

## Quick Start

1. Download and run the Windows x64 Setup EXE from [GitHub Releases](https://github.com/Adna1206/karaoke-toolkit/releases).
2. Open Karaoke Toolkit and drag a karaoke ZIP into the window.
3. Choose **Karaoke Conversion → Convert ZIP to Audio+G** and select
   **Start**. The extracted audio and CDG go beside the ZIP under the default
   output settings.

Choose **Add Files** or **Add Folders** for a batch. When a tool opens a preview,
review the planned outputs and conflicts before applying it. [File workflows](docs/user/file-workflow-features.md)

> [!NOTE]
> Windows x64 is the validated desktop platform. The source tree also supports
> building Linux x64 and Apple Silicon packages. See the [release notes](docs/changelogs/README.md)
> for the features in each packaged version and the [packaging guide](docs/distribution/publishing.md)
> to build from source.

## What you can do

| Task | Tools |
| --- | --- |
| Convert karaoke files | Convert between **Audio+G**, **BIN**, and **ZIP**. Extract MP3+G from KMA or convert lossless Audio+G to MP3+G. Video conversion combines a track’s audio and existing CD+G graphics into an **MP4**, **MKV**, or **AVI**. [CLI conversion examples](docs/user/cli-examples.md) |
| Adjust gain, key, or tempo | Match loudness or adjust gain. Shift key while preserving tempo on audio, single-track karaoke ZIPs, and supported **MP4** and **AVI** files. Change tempo while preserving pitch on **Audio+G** and supported video. [Audio Tools](docs/user/audio-gain.md) |
| Manage archives | Repack karaoke ZIPs for compatibility or convert supported archives such as **7z** and **RAR** to ZIP. [Archive workflows](docs/user/file-workflow-features.md#convert-archive-to-zip) |
| Edit names and tags | Clean filenames, change the leading Track ID separator, rename by pattern, and preview metadata edits. [File workflows](docs/user/file-workflow-features.md) · [Tagging](docs/user/tagging.md) |
| Organize a library | Group by alphabet, Track ID, or Disc ID. Flatten folders to a chosen depth or through all subfolders. [Organization](docs/user/file-workflow-features.md#group-files-and-folders) · [Track ID grouping](docs/user/track-grouping.md) |
| Check files and report results | Validate karaoke files, quarantine damaged files when requested, generate CUE/TXT listings, and export completion reports. [Validation](docs/user/file-workflow-features.md#validation-and-damaged) · [Reports](docs/user/file-workflow-features.md#completion-reports) |

Desktop key and tempo changes save copies beside each input with names such
as `ABC-001 (Key +2 st).zip` or `ABC-001 (Tempo 102%).mp4`. Use **Browse** to
send a batch to one folder. **Delete originals** starts unchecked and works
with either destination. [Output folders and originals](docs/user/audio-gain.md#output-folders-and-originals)

If a run is interrupted, **Recover and resume** checks its saved state before
continuing. [Crash recovery](docs/user/crash-recovery.md)

Experimental CD+G ripping uses cdrdao. Physical-drive validation remains open.
See [disc ripping](docs/user/disc-ripping.md) and the [roadmap](docs/ROADMAP.md).

## Automation

Use the bundled CLI for scripts, dry runs, and JSON reports. From the folder
containing the Windows executable, list available operations with:

```powershell
.\karaoke-toolkit.exe operations
```

Save desktop recipes for repeatable batches, or connect a compatible client
to the local MCP server, which defaults to read-only mode. Find setup and
copyable examples in **Settings → Integrations**. [CLI](docs/user/cli.md) · [Recipes](docs/user/recipes.md) · [MCP](docs/user/mcp.md)

## Development

Use the .NET 10 SDK from the repository root.

```powershell
dotnet build KaraokeToolkit.slnx
dotnet test KaraokeToolkit.Tests/KaraokeToolkit.Tests.csproj -c Release
```

The solution contains the Avalonia app, shared processing core, CLI, MCP server,
and test suite. Audio and video processing use bundled FFmpeg, and archive
processing uses SharpCompress. Builds fetch pinned native packages on cache
misses and verify their checksums. [Project guides](docs/README.md) · [Native runtime](docs/distribution/audio-runtime.md) · [Repository guidance](AGENTS.md)

[Contributing](docs/CONTRIBUTING.md) · [Support](docs/SUPPORT.md) ·
[Security policy](docs/SECURITY.md) · [Code of conduct](docs/CODE_OF_CONDUCT.md)

Copyright © 2026 André Almeida (ADNA). Karaoke Toolkit is inspired by MP3+G
Toolz. The maintainer directs the project and its architecture. Both the
maintainer and AI tools contribute code, and AI drafts most documentation.

Karaoke Toolkit is licensed under GPL-3.0-or-later and comes without warranty.
Third-party components retain their own licences. [GPL licence](LICENSE) ·
[Application notice](NOTICE.txt) · [Third-party licence inventory](licenses/README.md)
