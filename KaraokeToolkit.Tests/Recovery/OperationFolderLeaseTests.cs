using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Tests.Recovery;

public class OperationFolderLeaseTests
{
    [Fact]
    public void SameTreeIsExclusiveAndSiblingPrefixesAreIndependent()
    {
        string root = TestMediaFixture.NewFolder();
        string folder = Directory.CreateDirectory(Path.Combine(root, "ABC")).FullName;
        string file = Path.Combine(folder, "track.cdg");
        File.WriteAllText(file, "graphics");
        string nested = Path.Combine(folder, "Disc 1");
        using var first = OperationFolderLease.Acquire(OperationFolderLease.InputFolders([file, folder, nested]));
        foreach (string other in new[] { root, folder, nested, Path.Combine(folder, "..", "ABC", ".") })
        {
            var error = Assert.Throws<OperationFolderInUseException>(() => OperationFolderLease.Acquire([other]));
            Assert.Contains(error.Folder, error.Message);
        }
        if (OperatingSystem.IsWindows())
            Assert.Throws<OperationFolderInUseException>(() => OperationFolderLease.Acquire([folder.ToLowerInvariant()]));
        using var second = OperationFolderLease.Acquire([Path.Combine(root, "ABC2")]);
        Assert.False(Directory.Exists(nested));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public void PreviewCanAddAParentDestinationAndReleasesEverythingOnConflict()
    {
        string root = TestMediaFixture.NewFolder();
        string source = Path.Combine(root, "Input");
        string output = Path.Combine(root, "Output");
        using var first = OperationFolderLease.Acquire([source]);
        using var other = OperationFolderLease.Acquire([output]);
        Assert.Throws<OperationFolderInUseException>(() => first.Include([root]));
        using var next = OperationFolderLease.Acquire([source]);
        other.Dispose();
        next.Include([root, source, output]);
        Assert.Throws<OperationFolderInUseException>(() => OperationFolderLease.Acquire([output]));
        next.Dispose();
        using var finished = OperationFolderLease.Acquire([root]);
    }

    [Fact]
    public async Task SimultaneousStartsHaveExactlyOneOwner()
    {
        string folder = TestMediaFixture.NewFolder();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contenders = Enumerable.Range(0, 8).Select(async _ =>
        {
            await start.Task;
            try { return OperationFolderLease.Acquire([folder]); }
            catch (OperationFolderInUseException) { return null; }
        }).ToArray();
        start.SetResult();
        var acquired = await Task.WhenAll(contenders);
        try { Assert.Single(acquired.OfType<OperationFolderLease>()); }
        finally { foreach (var lease in acquired) lease?.Dispose(); }
        using var unlocked = OperationFolderLease.Acquire([folder]);
    }
}
