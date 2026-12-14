# Current handoff

2026-12-14 · `fix/grouping-empty-folders` · base `7d996e6` · version 2026.12.1.

## Recursive grouping

This fix covers Core, tests and documentation for [Group by Track ID](user/track-grouping.md).
Recursive file moves save selected source roots for [recovery](user/crash-recovery.md).
After successful moves, cleanup checks the affected subfolders deepest first,
preserving selected roots and unrelated or nonempty folders. Copy and whole-folder
operations are unchanged. Alphabet and Disc ID still group within each source folder.

## Windows verification

`scripts/Test.ps1 -NoRestore -Filter 'FullyQualifiedName~TrackGrouping'` could
not replace the StandaloneTests FFmpeg aom.dll. Used a separate build output.

```powershell
dotnet test KaraokeToolkit.Tests/KaraokeToolkit.Tests.csproj -c Release --no-restore -m:1 -p:UsedAvaloniaProducts= -p:ArtifactBuildName=GroupingCleanupTests --filter 'FullyQualifiedName~TrackGrouping'
dotnet test KaraokeToolkit.Tests/KaraokeToolkit.Tests.csproj -c Release --no-build -m:1 -p:UsedAvaloniaProducts= -p:ArtifactBuildName=GroupingCleanupTests --filter 'FullyQualifiedName~FileOperations|FullyQualifiedName~Recovery|FullyQualifiedName~TrackGrouping'
```

74 focused tests passed. The broader run passed all 276 tests, including the
focused tests. Git diff and local documentation link checks passed.
No live desktop or non-Windows verification.

## Next check

Try a recursive Move in the desktop preview with one unchecked track and verify
that its source folder remains. The [backlog](todo.md) tracks separate release
and workflow work.
