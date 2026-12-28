using System.Text.Json;
using KaraokeToolkit.App.Features.Main;
using KaraokeToolkit.Cli;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Mcp;
using KaraokeToolkit.Tests.App.Main;
using ModelContextProtocol;

namespace KaraokeToolkit.Tests.Execution;

/// <summary>Exercise the same roots through different entry points within one process.
/// Separate CLI and stdio process tests cover operating-system sharing.</summary>
public class SharedFolderAccessTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private readonly string settings = Path.Combine(TestMediaFixture.NewFolder(), "settings.xml");
    private RecoveryStore Store => new(Path.Combine(Path.GetDirectoryName(settings)!, "Recovery"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnattendedRunHoldsInputsAndOutputsAgainstOtherClientsUntilFinished(bool mcpOwnsRun)
    {
        string input = TestMediaFixture.NewFolder(), output = TestMediaFixture.NewFolder();
        string other = TestMediaFixture.NewFolder();
        TestMediaFixture.Seed(input, OperationId.ZipToBin, "keep");
        TestMediaFixture.Seed(other, OperationId.ZipToBin, "keep");
        var service = new OperationExecutionService(Store);
        var cli = new CliApplication(service);
        using var mcp = new McpOperationsService(new(true), service, service);
        var window = new MainViewModel(settings);
        window.SelectedOperation = window.Operations.Single(choice => choice.IsValidation);
        string source = Path.Combine(input, "song.zip");
        var request = new OperationRequest(OperationId.ZipToAudioG, [source])
        {
            Options = new() { DeleteOldFiles = false, AutoCreateCueText = false }, OutputFolder = output
        };
        using var cancellation = new CancellationTokenSource(Timeout);
        using var pause = new OperationPause(cancellation.Token);
        var reached = pause.RequestAsync();
        var execution = Task.Run(async () =>
        {
            if (mcpOwnsRun)
                Assert.False((await mcp.RunAsync(request, true, null, cancellation.Token)).HasIssues);
            else
                Assert.Equal(0, await cli.RunAsync(["run", "zip-to-audiog", source, "--output", output, "--no-cue-text", "--quiet"],
                    new StringWriter(), new StringWriter(), cancellation.Token));
        }, cancellation.Token);
        try
        {
            Assert.Same(reached, await Task.WhenAny(reached, execution).WaitAsync(Timeout));
            Assert.True(await reached);
            foreach (string folder in new[] { input, output })
            {
                window.SetInputs([folder]);
                await window.StartCommand.ExecuteAsync(null);
                Assert.Equal(RunStatus.Warning, window.StatusOutcome);
                Assert.Contains(folder, window.Status);
                Assert.False(window.ShowProgress);
                Assert.Null(window.LastReport);
                if (mcpOwnsRun)
                    await AssertCliBusyAsync(cli, folder, ["validate-karaoke-files", folder]);
                else
                    await Assert.ThrowsAsync<McpException>(() => mcp.PlanAsync(new(OperationId.ValidateKaraoke, [folder]), default));
            }

            window.SetInputs([other]);
            await window.StartCommand.ExecuteAsync(null);
            Assert.Equal(RunStatus.Success, window.StatusOutcome);
            Assert.False(execution.IsCompleted);
            Assert.False(File.Exists(Path.Combine(output, "song.wav")));
        }
        finally
        {
            pause.Resume();
            await execution.WaitAsync(Timeout);
        }
        Assert.True(File.Exists(Path.Combine(output, "song.wav")));
        using var released = OperationFolderLease.Acquire([input, output]);
    }

    [Fact]
    public async Task MissingInputsDoNotExpandTheSelectionAndInvalidOutputFailsBeforeRecoveryChecks()
    {
        string parent = TestMediaFixture.NewFolder();
        string missing = Path.Combine(parent, "Gone");
        string active = Directory.CreateDirectory(Path.Combine(parent, "Active")).FullName;
        using var busy = OperationFolderLease.Acquire([active]);
        Assert.Equal(missing, Assert.Single(OperationFolderLease.InputFolders([missing])));
        var service = new OperationExecutionService(Store);
        await Assert.ThrowsAsync<FileNotFoundException>(() => service.ExecuteAsync(new(OperationId.ZipToBin, [missing])));
        var invalid = new OperationRequest(OperationId.ZipToBin, [parent]) { OutputFolder = active };
        var error = await Assert.ThrowsAsync<ArgumentException>(() => service.ExecuteAsync(invalid));
        Assert.Contains("outside", error.Message);
        Assert.Empty(Directory.GetFileSystemEntries(active));
    }

    [Fact]
    public async Task GroupingCannotBorrowAPreviewReservationThatOmitsTheOutput()
    {
        string input = TestMediaFixture.NewFolder(), output = TestMediaFixture.NewFolder();
        var service = new OperationExecutionService(Store);
        using var preview = OperationFolderLease.Acquire([input]);
        var request = new OperationRequest(OperationId.GroupByTrackId, [input]) { OutputFolder = output };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ExecuteGroupingAsync(request, null, reservation: preview));
        Assert.Contains(output, error.Message);
        Assert.Throws<OperationFolderInUseException>(() => OperationFolderLease.Acquire([input]));
        Assert.Empty(Directory.GetFileSystemEntries(output));
    }

    [Fact]
    public async Task NonRecursiveInputStillChecksUnindexedJobsInsideOutput()
    {
        string input = TestMediaFixture.NewFolder(), output = TestMediaFixture.NewFolder();
        string nested = Directory.CreateDirectory(Path.Combine(output, "Album")).FullName;
        TestMediaFixture.Seed(input, OperationId.ZipToBin, "keep");
        TestMediaFixture.Seed(nested, OperationId.ZipToBin, "keep");
        var independentIndex = new RecoveryStore(TestMediaFixture.NewFolder());
        using (new RunSession(independentIndex, new(OperationId.ZipToBin, nested, new()),
            OverwritePolicy.Fail, [Path.Combine(nested, "song.zip")])) { }
        var service = new OperationExecutionService(Store);
        var request = new OperationRequest(OperationId.ZipToAudioG, [input])
        {
            Options = new() { RecurseFolders = false, DeleteOldFiles = false, AutoCreateCueText = false },
            OutputFolder = output
        };
        var error = await Assert.ThrowsAsync<IOException>(() => service.ExecuteAsync(request));
        Assert.Contains("Recover", error.Message);
        Assert.Empty(Directory.GetFiles(output));
        Assert.Single(independentIndex.Find());
        using var released = OperationFolderLease.Acquire([input, output]);
    }

    [Fact]
    public async Task CancellationDuringDiscoveryReleasesAllSelectedFolders()
    {
        string input = TestMediaFixture.NewFolder(), output = TestMediaFixture.NewFolder();
        TestMediaFixture.Seed(input, OperationId.ZipToBin, "keep");
        var cli = new CliApplication(new OperationExecutionService(Store));
        using var cancellation = new CancellationTokenSource(Timeout);
        using var pause = new OperationPause(cancellation.Token);
        var reached = pause.RequestAsync();
        var execution = Task.Run(() => cli.RunAsync(["run", "zip-to-audiog", input, "--output", output,
            "--no-cue-text", "--quiet"], new StringWriter(), new StringWriter(), cancellation.Token), cancellation.Token);
        try
        {
            Assert.True(await reached.WaitAsync(Timeout));
            Assert.Throws<OperationFolderInUseException>(() => OperationFolderLease.Acquire([input]));
            Assert.Throws<OperationFolderInUseException>(() => OperationFolderLease.Acquire([output]));
        }
        finally
        {
            cancellation.Cancel();
            await execution.WaitAsync(Timeout);
        }
        Assert.Equal(130, await execution);
        Assert.Empty(Directory.GetFileSystemEntries(output));
        Assert.True(File.Exists(Path.Combine(input, "song.zip")));
        using var released = OperationFolderLease.Acquire([input, output]);
    }

    [Fact]
    public async Task UnattendedWritesRespectPendingWorkFromAnotherInputAndReleaseOnFailure()
    {
        string source = TestMediaFixture.NewFolder(), other = TestMediaFixture.NewFolder(), output = TestMediaFixture.NewFolder();
        TestMediaFixture.Seed(other, OperationId.ZipToBin, "keep");
        string journal = Interrupt(source, output);
        var service = new OperationExecutionService(Store);
        var cli = new CliApplication(service);
        using var mcp = new McpOperationsService(new(true), service, service);
        await AssertCliBusyAsync(cli, source, ["run", "zip-to-audiog", other, "--output", output, "--no-cue-text"]);
        var busy = await Assert.ThrowsAsync<McpException>(() => mcp.RunAsync(
            new(OperationId.ZipToAudioG, [other]) { OutputFolder = output }, true, null, default));
        Assert.Contains(source, busy.Message);
        Assert.Equal(journal, Assert.Single(Store.Find()).JournalPath);
        Assert.Empty(Directory.GetFileSystemEntries(output));
        using var released = OperationFolderLease.Acquire([other, output]);
    }

    [Fact]
    public async Task PausedDesktopRecoveryExcludesCompetingResumesButLeavesOtherJobsAvailable()
    {
        string source = TestMediaFixture.NewFolder(), output = TestMediaFixture.NewFolder();
        string other = TestMediaFixture.NewFolder(), otherOutput = TestMediaFixture.NewFolder();
        string first = Interrupt(source, output), second = Interrupt(other, otherOutput);
        var service = new OperationExecutionService(Store);
        var cli = new CliApplication(service);
        using var mcp = new McpOperationsService(new(true), service, service);
        var window = new MainViewModel(settings)
        {
            ChooseRecoveryAsync = jobs => Task.FromResult((jobs.Single(job => job.JournalPath == first),
                MainViewModel.RecoveryChoice.Resume))
        };
        var paused = PauseWorkflowTests.PauseAtStart(window);
        var recovery = window.CheckForRecoveryAsync();
        try
        {
            await paused.WaitAsync(Timeout);
            Assert.Equal(second, Assert.Single(mcp.ListRecovery([])).JournalPath);
            await AssertCliBusyAsync(cli, source, ["recover", first]);
            var blocked = await Assert.ThrowsAsync<McpException>(() => mcp.ResumeAsync(first, true, null, default));
            Assert.Contains(source, blocked.Message);
            await AssertCliBusyAsync(cli, output, ["validate-karaoke-files", output]);
            Assert.False((await mcp.ResumeAsync(second, true, null, default)).HasIssues);
            Assert.True(File.Exists(Path.Combine(otherOutput, "song.cdg")));
            Assert.Empty(Directory.GetFileSystemEntries(output));
            Assert.True(window.IsPaused);
            await window.RunProgress.TogglePauseCommand.ExecuteAsync(null);
            Assert.True(await recovery.WaitAsync(Timeout));
            Assert.Equal(RunStatus.Success, window.StatusOutcome);
            Assert.True(File.Exists(Path.Combine(output, "song.cdg")));
            Assert.Empty(Store.Find());
        }
        finally
        {
            if (window.IsBusy) window.CancelCommand.Execute(null);
            await recovery.WaitAsync(Timeout);
        }
    }

    private string Interrupt(string input, string output)
    {
        TestMediaFixture.Seed(input, OperationId.ZipToBin, "keep");
        using var session = new RunSession(Store, new(OperationId.ZipToAudioG, input,
            new() { DeleteOldFiles = false, AutoCreateCueText = false }) { OutputFolder = output },
            OverwritePolicy.Fail, [Path.Combine(input, "song.zip")]);
        return session.Journal;
    }

    [Fact]
    public async Task RecoveryListsStayAvailableAndBothAdaptersCheckTheSavedDestination()
    {
        string input = TestMediaFixture.NewFolder(), output = TestMediaFixture.NewFolder();
        string journal = Interrupt(input, output);
        var service = new OperationExecutionService(Store);
        var cli = new CliApplication(service);
        using var mcp = new McpOperationsService(new(true), service, service);
        using (OperationFolderLease.Acquire([output]))
        {
            Assert.Equal(journal, Assert.Single(mcp.ListRecovery([input])).JournalPath);
            await AssertCliBusyAsync(cli, output, ["recover", journal]);
            var blocked = await Assert.ThrowsAsync<McpException>(() => mcp.ResumeAsync(journal, true, null, default));
            Assert.Contains(output, blocked.Message);
            Assert.Equal(journal, Assert.Single(Store.Find()).JournalPath);
            Assert.Empty(Directory.GetFileSystemEntries(output));
            using var released = OperationFolderLease.Acquire([input]);
        }
        Assert.False((await mcp.ResumeAsync(journal, true, null, default)).HasIssues);
        Assert.True(File.Exists(Path.Combine(output, "song.wav")));
        Assert.Empty(Store.Find());
        using var finished = OperationFolderLease.Acquire([input, output]);
    }

    [Fact]
    public async Task CliReportAndQuarantineCheckFoldersBeforeChangingAnyFiles()
    {
        string input = TestMediaFixture.NewFolder(), reports = TestMediaFixture.NewFolder();
        string report = Path.Combine(reports, "summary.json");
        string bad = Path.Combine(input, "broken.zip");
        File.WriteAllText(bad, "broken");
        var cli = new CliApplication(new OperationExecutionService(Store));
        using (OperationFolderLease.Acquire([reports]))
            await AssertCliBusyAsync(cli, reports, ["quarantine", input, "--report", report]);
        using (OperationFolderLease.Acquire([input]))
            await AssertCliBusyAsync(cli, input, ["quarantine", input]);
        Assert.True(File.Exists(bad));
        Assert.False(File.Exists(report));
        Assert.False(Directory.Exists(Path.Combine(input, "Damaged")));
    }

    private static async Task AssertCliBusyAsync(CliApplication cli, string folder, string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        Assert.Equal(1, await cli.RunAsync([.. args, "--json", "--quiet"], output, error));
        Assert.Empty(error.ToString());
        using var response = JsonDocument.Parse(output.ToString());
        Assert.Contains(folder, response.RootElement.GetProperty("Error").GetString());
    }
}
