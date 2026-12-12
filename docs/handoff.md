# Current handoff

2026-12-13 · `master` · base `22b36ec` · version 2026.12.1 · previous tag `v2026.11.19`.

## Release scope

[2026.12.1 changelog](changelogs/2026.12.1.md) covers the mixed desktop
tempo preview, video key changes, file workflows, shared conflict review
and breaking CLI/MCP command changes. Use one flattening command for all
depths. Fixed recipe and recovery scopes remain internal. The shared Core project
pins System.Text.Json 11.0.1 and includes updated third-party notices.

The initial candidate failed packaged MCP startup because the shared folder held a .NET 10 JSON assembly. The Windows packaging script now checks both console entry points before packing.

## Windows verification

- `dotnet build --disable-build-servers KaraokeToolkit.Tests/KaraokeToolkit.Tests.csproj -c Release --no-restore -m:1 -p:UsedAvaloniaProducts= -p:ArtifactBuildName=StandaloneTests` succeeded with zero warnings and errors.
- `KaraokeToolkit.Tests.exe -parallelMode none -noColor` passed 1,060 tests, none skipped.
- Compared `operations --json` and MCP stdio `get_operations`. Both expose
  the new file commands. Experimental disc capture is CLI-only among these
  two interfaces. Tempo changes require the desktop preview.
- Local Markdown links and `git diff --check` passed.

The release commit includes all pending work. Check the [GitHub release](https://github.com/Adna1206/karaoke-toolkit/releases/tag/v2026.12.1)
for the Windows package and source archive after [packaging](distribution/publishing.md).
The next check is an installed Windows upgrade from the previous prerelease.
Physical disc capture, separate-volume removal and tempo playback in karaoke
players remain unverified. See the [backlog](todo.md).
