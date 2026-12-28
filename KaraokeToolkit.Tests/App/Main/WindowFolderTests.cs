using KaraokeToolkit.App.Features.Main;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Tests.App.Main;

public class WindowFolderTests
{
    private readonly string profile = TestMediaFixture.NewFolder();
    private MainViewModel Window() => new(Path.Combine(profile, "settings.xml"));
    private RecoveryStore Store => new(Path.Combine(profile, "Recovery"));

    private string Interrupt(string folder, string output = "")
    {
        TestMediaFixture.Seed(folder, OperationId.ZipToBin, "keep");
        var request = new ConversionRequest(OperationId.ZipToAudioG, folder,
            new() { DeleteOldFiles = false, AutoCreateCueText = false }) { OutputFolder = output };
        using var run = new RunSession(Store, request, OverwritePolicy.Fail, [Path.Combine(folder, "song.zip")]);
        return run.Journal;
    }

    [Fact]
    public async Task ManualRecoveryIncludesSelectedSharedDestinationFromAnotherProfile()
    {
        string root = TestMediaFixture.NewFolder();
        Directory.CreateDirectory(Path.Combine(root, SharedStorage.DirectoryName));
        string output = Directory.CreateDirectory(Path.Combine(root, "Output")).FullName;
        string journal = Interrupt(Path.Combine(root, "Input"), output);
        var other = new MainViewModel(Path.Combine(TestMediaFixture.NewFolder(), "settings.xml"));
        other.SetInputs([output]);
        string? offered = null;
        other.ConfirmRecoveryAsync = job =>
        {
            offered = job.JournalPath;
            return Task.FromResult(MainViewModel.RecoveryChoice.Later);
        };
        await other.CheckRecoveryCommand.ExecuteAsync(null);
        Assert.Equal(journal, offered);
    }

    [Fact]
    public async Task SelectingASingleFileInAnOccupiedTreeIsBlockedBeforePreview()
    {
        string parent = TestMediaFixture.NewFolder(), nested = Path.Combine(parent, "ABC");
        TestMediaFixture.Seed(nested, OperationId.ZipToBin, "keep");
        var window = Window();
        window.SelectedOperation = window.Operations.Single(op => op.Action == OperationId.RepackZip);
        window.SetInputs([Path.Combine(nested, "song.zip")]);
        int previews = 0;
        window.ConfigureZipRepackAsync = _ => { previews++; return Task.FromResult<KaraokeToolkit.App.Features.ZipRepack.ZipRepackSubmission?>(null); };
        using (OperationFolderLease.Acquire([parent]))
        {
            await window.StartCommand.ExecuteAsync(null);
            Assert.Equal(0, previews);
            Assert.Equal(RunStatus.Warning, window.StatusOutcome);
            Assert.Contains(parent, window.Status);
            Assert.False(window.ShowProgress);
            Assert.False(window.IsBusy);
            Assert.Empty(Store.Find());
        }
        await window.StartCommand.ExecuteAsync(null);
        Assert.Equal(1, previews);
        using var released = OperationFolderLease.Acquire([parent]);
    }

    [Fact]
    public async Task DestinationChosenDuringGroupingCannotOverlapAnotherWindow()
    {
        string input = TestMediaFixture.NewFolder(), destination = TestMediaFixture.NewFolder();
        string track = Path.Combine(input, "ABC33601 - Artist - Title.zip");
        File.WriteAllText(track, "untouched");
        var window = Window();
        window.SelectedOperation = window.Operations.Single(op => op.IsTrackGrouping);
        window.SetInputs([input]);
        window.ConfigureTrackGroupingAsync = async dialog =>
        {
            dialog.SetSelectedDestination(destination);
            await dialog.PreviewAsync();
            return dialog.GetSubmission();
        };
        using (OperationFolderLease.Acquire([Path.Combine(destination, "Other")]))
        {
            await window.StartCommand.ExecuteAsync(null);
            Assert.Equal(RunStatus.Warning, window.StatusOutcome);
            Assert.Contains(destination, window.Status);
            Assert.False(window.ShowProgress);
            Assert.False(window.IsBusy);
            Assert.Equal("untouched", File.ReadAllText(track));
            Assert.Empty(Directory.GetFileSystemEntries(destination));
            Assert.Empty(Store.Find());
            using var returned = OperationFolderLease.Acquire([input]);
        }
        await window.StartCommand.ExecuteAsync(null);
        Assert.Equal(RunStatus.Success, window.StatusOutcome);
        Assert.False(File.Exists(track));
        Assert.Single(Directory.GetFiles(destination, "*.zip", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task MultipleInterruptedRunsAreSelectedIndividuallyIncludingDamagedJournals()
    {
        string first = TestMediaFixture.NewFolder(), second = TestMediaFixture.NewFolder();
        string firstJournal = Interrupt(first), secondJournal = Interrupt(second);
        string damaged = Interrupt(TestMediaFixture.NewFolder());
        File.WriteAllText(damaged, "broken checkpoint");
        var window = Window();
        window.ChooseRecoveryAsync = jobs =>
        {
            Assert.Equal(3, jobs.Count);
            Assert.NotNull(jobs[^1].Problem);
            return Task.FromResult((jobs.Single(j => j.JournalPath == secondJournal), MainViewModel.RecoveryChoice.Resume));
        };
        Assert.True(await window.CheckForRecoveryAsync());
        Assert.True(File.Exists(Path.Combine(second, "song.cdg")));
        Assert.False(File.Exists(Path.Combine(first, "song.cdg")));
        Assert.True(window.RecoveryAvailable);
        Assert.Equal(2, Store.Find().Count);
        Assert.Equal("broken checkpoint", File.ReadAllText(damaged));

        var other = Window();
        other.ChooseRecoveryAsync = jobs => Task.FromResult((jobs.Single(j => j.JournalPath == damaged),
            MainViewModel.RecoveryChoice.Abandon));
        Assert.True(await other.CheckForRecoveryAsync());
        Assert.True(other.RecoveryAvailable);
        Assert.Equal("broken checkpoint", File.ReadAllText(damaged));
        Assert.Equal(firstJournal, Assert.Single(Store.Find()).JournalPath);
        window.ChooseRecoveryAsync = jobs => Task.FromResult((Assert.Single(jobs), MainViewModel.RecoveryChoice.Resume));
        await window.CheckRecoveryCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(first, "song.cdg")));
        Assert.False(window.RecoveryAvailable);
        Assert.Empty(Store.Find());
    }

    [Fact]
    public async Task DamagedWorkflowDoesNotBlockAnotherLibraryOrAllowUnsafeResume()
    {
        string broken = TestMediaFixture.NewFolder(), independent = TestMediaFixture.NewFolder();
        string record = Path.Combine(Directory.CreateDirectory(Path.Combine(broken,
            ".karaoke-job-workflow-" + Guid.NewGuid().ToString("N"))).FullName, "workflow.json");
        File.WriteAllText(record, "incomplete");
        Store.Register(record, [broken]);
        Assert.Empty(Store.FindOverlapping([independent], recurse: false));
        var window = Window();
        window.ConfirmRecoveryAsync = _ => Task.FromResult(MainViewModel.RecoveryChoice.Resume);
        Assert.True(await window.CheckForRecoveryAsync());
        Assert.True(window.RecoveryAvailable);
        Assert.Equal(RunStatus.Warning, window.StatusOutcome);
        Assert.Contains("could not be read safely", window.Status);
        Assert.False(window.ShowProgress);
        Assert.Equal("incomplete", File.ReadAllText(record));
        Assert.False(File.Exists(record + ".abandoned"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoWindowsCanResumeDifferentJobsOnlyWithIndependentDestinations(bool sharedOutput)
    {
        string output = TestMediaFixture.NewFolder(), otherOutput = sharedOutput ? output : TestMediaFixture.NewFolder();
        string firstRecord = Interrupt(TestMediaFixture.NewFolder(), output);
        string secondRecord = Interrupt(TestMediaFixture.NewFolder(), otherOutput);
        var first = Window();
        var second = Window();
        first.ChooseRecoveryAsync = jobs => Task.FromResult((jobs.Single(job => job.JournalPath == firstRecord),
            MainViewModel.RecoveryChoice.Resume));
        second.ChooseRecoveryAsync = jobs => Task.FromResult((jobs.Single(job => job.JournalPath == secondRecord),
            MainViewModel.RecoveryChoice.Resume));
        var timeout = TimeSpan.FromSeconds(15);
        var paused = PauseWorkflowTests.PauseAtStart(first);
        var recovery = first.CheckForRecoveryAsync();
        try
        {
            await paused.WaitAsync(timeout);
            Assert.True(await second.CheckForRecoveryAsync().WaitAsync(timeout));
            Assert.True(first.IsPaused);
            Assert.False(File.Exists(Path.Combine(output, "song.cdg")));
            if (sharedOutput)
            {
                Assert.Equal(RunStatus.Warning, second.StatusOutcome);
                Assert.Contains(output, second.Status);
                Assert.False(second.ShowProgress);
                Assert.Equal(secondRecord, Assert.Single(Store.Find()).JournalPath);
            }
            else
            {
                Assert.Equal(RunStatus.Success, second.StatusOutcome);
                Assert.True(File.Exists(Path.Combine(otherOutput, "song.cdg")));
                Assert.Empty(Store.Find());
            }
            await first.RunProgress.TogglePauseCommand.ExecuteAsync(null);
            Assert.True(await recovery.WaitAsync(timeout));
            Assert.Equal(RunStatus.Success, first.StatusOutcome);
            Assert.True(File.Exists(Path.Combine(output, "song.cdg")));
            Assert.Equal(sharedOutput, first.RecoveryAvailable);
            Assert.Equal(sharedOutput ? 1 : 0, Store.Find().Count);
        }
        finally
        {
            if (first.IsBusy) first.CancelCommand.Execute(null);
            await recovery.WaitAsync(timeout);
        }
    }

    [Fact]
    public async Task FolderOnlyRecoverySurvivesLaterAndAnotherWindowCanFinishIt()
    {
        string input = TestMediaFixture.NewFolder();
        string journal = Interrupt(input);
        File.Delete(Store.IndexPath(journal));
        Assert.Empty(Store.Find());
        var window = Window();
        window.SetInputs([input]);
        window.ConfirmRecoveryAsync = _ => Task.FromResult(MainViewModel.RecoveryChoice.Later);
        await window.StartCommand.ExecuteAsync(null);
        Assert.True(window.ShowRecoverButton);
        Assert.False(File.Exists(Path.Combine(input, "song.cdg")));

        var other = Window();
        other.ConfirmRecoveryAsync = _ => Task.FromResult(MainViewModel.RecoveryChoice.Resume);
        window.ChooseRecoveryAsync = async jobs =>
        {
            var selected = Assert.Single(jobs);
            Assert.True(await other.CheckForRecoveryAsync(input));
            return (selected, MainViewModel.RecoveryChoice.Abandon);
        };
        await window.CheckRecoveryCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(input, "song.cdg")));
        Assert.Equal(RunStatus.Success, other.StatusOutcome);
        Assert.Equal(RunStatus.Warning, window.StatusOutcome);
        Assert.Contains("no longer available", window.Status);
        Assert.False(window.RecoveryAvailable);
        Assert.False(File.Exists(journal + ".abandoned"));
        Assert.Empty(Store.Find(input));
    }

    [Fact]
    public async Task IndexedDestinationBlocksNewWorkEvenWhileAnotherWindowInspectsTheJournal()
    {
        string source = TestMediaFixture.NewFolder(), destination = TestMediaFixture.NewFolder();
        string journal = Interrupt(source, destination);
        using var inspecting = RunSession.Lease(Path.GetDirectoryName(journal)!, inspect: true);
        var window = Window();
        window.SelectedOperation = window.Operations.Single(op => op.Action == OperationId.RepackZip);
        window.SetInputs([destination]);
        RecoveryJob? offered = null;
        window.ConfirmRecoveryAsync = job =>
        {
            offered = job;
            return Task.FromResult(MainViewModel.RecoveryChoice.Later);
        };
        await window.StartCommand.ExecuteAsync(null);
        Assert.Equal(journal, offered?.JournalPath);
        Assert.Equal(RunStatus.Warning, window.StatusOutcome);
        Assert.Empty(Directory.GetFileSystemEntries(destination));
        Assert.False(window.IsBusy);
        Assert.False(window.ShowProgress);
        using var released = OperationFolderLease.Acquire([destination]);
    }

    [Fact]
    public async Task RecoveryChecksBothTheSavedSourceAndDestinationBeforeStarting()
    {
        string source = TestMediaFixture.NewFolder(), destination = TestMediaFixture.NewFolder();
        string journal = Interrupt(source, destination);
        Assert.Equal(journal, Assert.Single(Store.FindOverlapping([destination], recurse: false)).JournalPath);
        Assert.Empty(Store.FindOverlapping([TestMediaFixture.NewFolder()], recurse: false));
        var window = Window();
        window.ConfirmRecoveryAsync = _ => Task.FromResult(MainViewModel.RecoveryChoice.Resume);
        using (OperationFolderLease.Acquire([destination]))
        {
            Assert.True(await window.CheckForRecoveryAsync());
            Assert.Equal(RunStatus.Warning, window.StatusOutcome);
            Assert.Contains(destination, window.Status);
            Assert.False(window.ShowProgress);
            Assert.True(window.RecoveryAvailable);
            Assert.Empty(Directory.GetFileSystemEntries(destination));
            Assert.Equal(journal, Assert.Single(Store.Find()).JournalPath);
        }
        Assert.True(await window.CheckForRecoveryAsync());
        Assert.Equal(RunStatus.Success, window.StatusOutcome);
        Assert.True(File.Exists(Path.Combine(destination, "song.cdg")));
        Assert.Empty(Store.Find());
    }
}
