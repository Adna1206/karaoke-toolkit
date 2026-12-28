# Test structure

KaraokeToolkit.Tests is the shared suite for Core engines, App and CLI behaviour,
including MCP protocol and adapter tests. The product-wide name reflects that scope;
separate project-specific suites can be introduced if dependencies or execution
requirements warrant it. It owns standalone tests, deterministic fixtures and opt-in
benchmarks. Test namespaces match their feature folders. Tests assert explicit
format and workflow expectations using self-contained fixtures.

- Conversion: conversions, input selection, capabilities, file safety and output policies.
- Execution: catalogue completeness, stable persisted IDs, interface registrations, cooperative pausing across operations and old-schema request/recovery compatibility.
  `SharedFolderAccessTests` checks concurrent desktop, CLI and MCP operations,
  saved destinations, reports and recovery. CLI and MCP process tests also
  exercise operating-system folder locks across real process boundaries.
  `SharedStorageTests` uses a provisioned coordination directory with independent
  recovery indexes. The queued conversion crash worker uses its own temporary
  directory. These fixtures test local OS locks and discovery. To verify SMB,
  map a subdirectory on one Windows computer and use its UNC path on another.
  Pause a run, check that overlapping launches fail and siblings work, then
  interrupt the first client and recover from the second using disposable media.
- Archives: compression, extraction, batch ZIP contracts and compatibility repacking.
- Audio: FFmpeg encoding/decoding, sample fidelity, timing and lossless transcoding.
- Video: karaoke video encoding and synchronization.
- Tagging: custom patterns, numeric tracks, media/tag readback, decoded-audio fidelity, ZIP member names and graphics, stale previews, cleanup controls and interrupted publication.
- FileOperations: organization, flattening, cleanup, CUE/TXT, quarantine and restoration.
- Validation: structural checks, pairing, CRCs and excluded folders.
- Recovery: interrupted conversions/recipes/tagging, process termination, folder reservations, frozen move plans and file transactions.
- Reporting: report contents and consistent headers.
- Settings: persistence, defaults, validation and atomic saves.
- DiscRipping: synthetic images, fake drives, subchannels and native-tool process handling.
- Recipes: chaining, settings snapshots and workflow execution.
- App: screen/view-model tests grouped by their App feature or shared responsibility.
  `App/Main/WindowFolderTests` covers input and destination conflicts, stale
  prompts and choosing among healthy and damaged jobs. `PauseWorkflowTests`
  checks that separate windows control their own runs while paused.
- Cli: parsing/settings, unattended policies, output/exit codes, executable processes and adapter integration.
- Mcp: explicit exposure, access policy, safe options, protocol schemas and real stdio client calls.
  Progress ordering is checked directly on stdio before the tool response; SDK client
  notification callbacks may execute concurrently and do not establish wire order.
- Benchmarks: opt-in FFmpeg measurements; never timing assertions in unit tests.
- Support: TestMediaFixture, synchronous progress, artifact paths and controlled test-child entry point.

## Contract coverage

Integration and contract suites exercise the following behaviours:

| Area | Coverage |
| --- | --- |
| BIN conversions and file handling | Conversion/ConversionContractTests: literal sector layout, exact lossless bytes, source deletion/retention, recursion, collisions, invalid inputs, cancellation and empty folders |
| MP3/OGG fidelity | Audio/AudioConversionContractTests: duration, source sample correlation/alignment and unchanged CDG |
| Key and tempo | Audio/AudioKeyTests, Audio/AudioTempoTests, Audio/CdgTempoSchedulerTests and Video/VideoKeyTests and VideoTempoTests: pitch and cue timing, CDG scheduling, output naming, stream handling, and recovery of original removal |
| Compressed Audio+G to BIN | Audio/AudioConversionContractTests: every decoded PCM byte and CDG symbol, including sector padding |
| Ten ZIP create/extract scenarios | Archives/BatchZipContractTests: supported audio extensions, member names/payloads, Store/Deflate, recursion, deletion, metadata, overwrite, empty input and cancellation |
| File maintenance | FileOperations/MaintenanceContractTests: filename cleanup, CUE/TXT generation and readable WMA |
| Operation capabilities | Conversion/CapabilityContractTests: all catalog actions, deferred features and unverified optical operations |
| Settings compatibility | Settings/SettingsTests and SharedSettingsTests: pinned defaults, versioned XML, escaped values, partial entries and retryable preview cleanup |
| Native processes and recovery | Conversion callback-failure recovery plus DiscRipping/CdrdaoProcessTests and CdrdaoReaderTests: errors, missing/malformed captures, bounded pipe draining, cancellation/timeout and child reaping |

Ambiguous same-named audio pairs are rejected and left intact rather than silently
choosing one format. Cancellation stops unpublished work while preserving completed
groups. Tests assert these safety contracts explicitly.

Run everything with:

```powershell
dotnet test KaraokeToolkit.Tests/KaraokeToolkit.Tests.csproj
```

GitHub Actions runs the [full Windows suite](../../.github/workflows/windows-tests.yml)
through `scripts/Test.ps1` on pushes to `master` and on manual dispatch. The
[CLI platform matrix](../../.github/workflows/cli-platforms.yml) runs a filtered
suite on Windows, Linux and macOS for relevant pull requests or on manual
dispatch. A new commit cancels an older matrix run for the same pull request.
Both workflows retain available TRX reports after test failures and cache the
pinned native archives by runner OS, architecture and vendor manifest hashes.
The build verifies the SHA-256 checksums before using the archives.

Run the standalone contract suites with:

```powershell
dotnet test KaraokeToolkit.Tests/KaraokeToolkit.Tests.csproj --filter FullyQualifiedName~ContractTests
```

Use .NET 10 tooling and the appropriate bundled FFmpeg runtime for integration tests.
Windows-specific Explorer tests still exercise the registry. Disc tests use a controlled
child of this test executable and synthetic media, without requiring an optical drive.
Add `--collect "XPlat Code Coverage"` to `dotnet test` to generate a Cobertura
report. The collector excludes compiled Avalonia markup (`*.axaml`) because
its generated symbol names can contain characters that XML cannot encode.
The test project uses xUnit v3 with the VSTest adapter. Its custom entry point
handles worker and benchmark switches before passing test invocations to xUnit.
The xUnit1051 analyzer suggests using the runner's cancellation token in tests.
Linux/macOS build preparation needs PowerShell 7; native execution still needs testing
on each OS. A Windows test run does not establish native support on another platform.

Generated fixtures live under `artifacts/tests/runs/<run-id>/fixtures`, and reports under
`artifacts/tests/results`. See [artifacts](../distribution/artifacts.md). Audio benchmarks run through
this test executable and measure FFmpeg only; see [audio runtime](../distribution/audio-runtime.md).

### Same-volume move benchmark

The November 2026 Windows synthetic MP3/CDG benchmark used three warm-cache
runs per phase with **Metadata only** verification. For 120 pairs, median
runtime fell from 1.82 s with full journal rewrites to 1.16 s with per-group
checkpoints and 0.62 s with shared path checks. For 480 pairs, the corresponding
times were 8.12 s, 4.25 s, and 2.52 s.

With both changes active, xxHash128 and Metadata only took 2.93 s and 2.89 s
for 480 pairs totaling 52.5 MiB, and 4.33 s and 2.94 s for 3.77 GiB. Local raw
results are under `artifacts/benchmarks/` in `move-optimization-20261126` and
`optimized-verification-65f34221`. Production-library timing remains open.
