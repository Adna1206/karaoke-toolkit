using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Tests.Recovery;

public class SharedStorageTests
{
    private readonly string root = TestMediaFixture.NewFolder();
    private readonly RecoveryStore first = new(TestMediaFixture.NewFolder());
    private readonly RecoveryStore second = new(TestMediaFixture.NewFolder());
    private string Coordination => Path.Combine(root, SharedStorage.DirectoryName);
    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;

    public SharedStorageTests() => Directory.CreateDirectory(Coordination);

    [Fact]
    public void DriveLettersAndSubfolderMappingsResolveToTheSameShare()
    {
        if (!OperatingSystem.IsWindows()) return;
        string firstPath = SharedStorage.ResolveMapping(@"K:\ABC\Disc", @"\\server\music");
        string secondPath = SharedStorage.ResolveMapping(@"M:\Disc", @"\\server\music\ABC");
        Assert.Equal(@"\\server\music\ABC\Disc", firstPath);
        Assert.Equal(firstPath, secondPath);
        Assert.Equal(@"\\server\music", SharedStorage.Root(firstPath));
        Assert.True(SharedStorage.IsShareRoot(@"\\server\music"));
        Assert.False(SharedStorage.IsShareRoot(firstPath));
    }

    [Fact]
    public void ReadOnlyChecksNeverBootstrapOrFallBackAndReportsCannotUseLockStorage()
    {
        Assert.ThrowsAny<IOException>(() => OperationFolderLease.Acquire([root], readOnly: true));
        Assert.Empty(Directory.GetFileSystemEntries(Coordination));
        Assert.Throws<IOException>(() => OperationFolderLease.AcquireForFile(Path.Combine(Coordination, "report.json")));
    }

    [Fact]
    public void ForeignOrMisplacedCheckpointsCannotTargetLocalFiles()
    {
        string journal = Path.Combine(Folder("Input/.karaoke-job-run-test"), "run.json");
        Assert.Throws<IOException>(() => SharedRecoveryIndex.ValidateScope(journal, [TestMediaFixture.NewFolder()], null));
        Assert.Throws<IOException>(() => SharedRecoveryIndex.ValidateScope(journal, [root], "another-" + Environment.MachineName));
    }

    [Fact]
    public void SharedHandlesProtectOverlappingTreesAndSurviveLeftoverLockFiles()
    {
        string source = Folder("Source"), child = Folder("Source/Disc"), sibling = Folder("Other");
        using (var owner = OperationFolderLease.Acquire([source]))
        {
            Assert.NotEmpty(Directory.GetFiles(Coordination));
            Assert.Throws<OperationFolderInUseException>(() => OperationFolderLease.Acquire([root]));
            Assert.Throws<OperationFolderInUseException>(() => OperationFolderLease.Acquire([child]));
            Assert.Throws<OperationFolderInUseException>(() => OperationFolderLease.Acquire([source], readOnly: true));
            using var other = OperationFolderLease.Acquire([sibling]);
        }
        var files = Directory.GetFiles(Coordination);
        using var next = OperationFolderLease.Acquire([source], readOnly: true);
        Assert.Equal(files, Directory.GetFiles(Coordination));
    }

    [Fact]
    public async Task SecondProfileFindsAndResumesFromDestinationWithoutLocalIndex()
    {
        string input = Folder("Input"), output = Folder("Output"), sibling = Folder("Other");
        TestMediaFixture.Seed(input, OperationId.ZipToBin, "keep");
        string source = Path.Combine(input, "song.zip");
        var request = new ConversionRequest(OperationId.ZipToAudioG, input,
            new() { DeleteOldFiles = false, AutoCreateCueText = false }) { OutputFolder = output };
        string journal;
        using (var run = new RunSession(first, request, OverwritePolicy.Fail, [source]))
        {
            journal = run.Journal;
            run.Begin(source);
            Assert.Empty(second.Find(output));
        }
        File.Delete(first.IndexPath(journal));
        Assert.Empty(second.Find());
        Assert.Empty(second.Find(sibling));
        Assert.Equal(journal, Assert.Single(second.Find(output)).JournalPath);
        var (lease, pending) = await new OperationFolderAccess(second).ReserveAsync([output]);
        Assert.Null(lease);
        Assert.Equal(journal, Assert.Single(pending).JournalPath);
        using (var reserved = await RecoveryReservation.AcquireAsync(journal))
        {
            Assert.NotNull(reserved.Current);
            Assert.Throws<OperationFolderInUseException>(() => OperationFolderLease.Acquire([output]));
            await Assert.ThrowsAsync<OperationFolderInUseException>(() => RecoveryReservation.AcquireAsync(journal));
        }
        var result = await new OperationExecutionService(second).ResumeAsync(journal);
        Assert.False(result.HasIssues);
        Assert.True(File.Exists(Path.Combine(output, "song.cdg")));
        Assert.True(File.Exists(source));
        Assert.Empty(Directory.GetFiles(Coordination, "*.json"));
        Assert.Empty(first.Find(input));
    }

    [Fact]
    public void SharedWorkflowIsVisibleFromAnotherRootAndAbandonReleasesTheIndex()
    {
        string input = Folder("Input"), other = Folder("Other");
        using (var workflow = new WorkflowSession(first, new WorkflowData
        {
            Kind = RecoveryKind.Tagging, Roots = [input, other], Inputs = [input, other]
        })) Assert.Empty(second.Find(other));
        var job = Assert.Single(second.Find(other));
        Assert.Null(job.Problem);
        Assert.Equal(RecoveryKind.Tagging, job.Kind);
        second.Abandon(job);
        Assert.Empty(first.Find());
        Assert.Empty(Directory.GetFiles(Coordination, "*.json"));
    }

    [Fact]
    public void SharedIndexCannotPointOutsideTheLibrary()
    {
        File.WriteAllText(Path.Combine(Coordination, ".karaoke-job-run-invalid.json"),
            """{"Journal":"../.karaoke-job-run-invalid/run.json","Folders":["."]}""");
        Assert.Throws<IOException>(() => second.Find(root));
    }
}
