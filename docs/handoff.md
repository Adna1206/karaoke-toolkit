# Current handoff

2026-12-14 · `feature/filename-cleanup-preview` · base `0c87d8c` · version 2026.12.1.

## Clean Up Filenames

Core, App, CLI, MCP, test and documentation changes add
[configurable filename cleanup](user/file-workflow-features.md#clean-up-filenames).
The desktop saves applied rules and uses the shared selectable rename preview.
Configured standalone runs and explicit files use approved move recovery.
Recipes retain folder transactions. Existing unattended folder jobs without
cleanup settings retain legacy naming. See [operation contracts](development/operations.md#clean-up-filenames).

## Windows verification

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
dotnet test KaraokeToolkit.Tests/KaraokeToolkit.Tests.csproj -c Release --no-restore -m:1 -p:UsedAvaloniaProducts= -p:ArtifactBuildName=CleanupPreviewTests --filter 'FullyQualifiedName~FilenameRenameWorkflowTests|FullyQualifiedName~FilenameRenameServiceTests'
dotnet test KaraokeToolkit.Tests/KaraokeToolkit.Tests.csproj -c Release --no-build -m:1 -p:UsedAvaloniaProducts= -p:ArtifactBuildName=CleanupPreviewTests --filter 'FullyQualifiedName~Cleanup|FullyQualifiedName~FilenameRename|FullyQualifiedName~DefinitionTests|FullyQualifiedName~GuiWorkflowTests|FullyQualifiedName~FileOperations|FullyQualifiedName~Recovery|FullyQualifiedName~Recipes|FullyQualifiedName~CliWorkflowTests|FullyQualifiedName~McpTests|FullyQualifiedName~OperationContract|FullyQualifiedName~SettingsTests'
```

22 focused tests passed. All 397 tests in the broader run passed with local
test-host access after sandbox journal writes were denied. Diff and local
documentation link checks passed. No live GUI or non-Windows verification.

## Next check

Try the cleanup panel at a small window size. Check the highlighted name,
paired selection and ZIP member rows before applying.
