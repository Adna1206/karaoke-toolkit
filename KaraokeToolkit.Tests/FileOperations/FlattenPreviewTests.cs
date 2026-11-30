using KaraokeToolkit.App.Features.Flattening;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Tests.FileOperations;

public class FlattenPreviewTests
{
    [Theory]
    [InlineData(1, "B/C/song.zip", 1)]
    [InlineData(2, "C/song.zip", 2)]
    [InlineData(3, "song.zip", 3)]
    [InlineData(null, "song.zip", 3)]
    public async Task PlansTheFinalPathAndMovesEachItemOnce(int? levels, string relative, int removalCount)
    {
        string root = TestMediaFixture.NewFolder();
        string source = Write(root, "A/B/C/song.zip");
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var service = new FlattenFolderLayer(store);
        var plan = await service.PreviewPlanAsync([root, Path.Combine(root, "A")], levels);
        var selected = SelectAll(plan);
        var move = Assert.Single(plan.Moves);
        string destination = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(source));
        Assert.Equal(levels is 1 or 2, move.IsDirectory);
        Assert.Equal(removalCount, plan.FoldersToRemove(selected).Count);
        Assert.Empty(plan.Issues);

        var result = await service.ApplyPreviewAsync(plan, selected);

        Assert.Equal(removalCount + 1, result.Succeeded);
        Assert.Equal("media", File.ReadAllText(destination));
        Assert.False(Directory.Exists(Path.Combine(root, "A")));
        Assert.Empty(store.Find());
    }

    [Fact]
    public async Task ChangingDepthAndClearingASourceBranchUpdatesCleanupAndLeavesTheBranchInPlace()
    {
        string root = TestMediaFixture.NewFolder();
        string audio = Write(root, "Disc 1/Tracks One/First.mp3");
        string graphics = Write(root, "Disc 1/Tracks One/First.cdg");
        Write(root, "Disc 2/Tracks Two/Second.zip");
        Directory.CreateDirectory(Path.Combine(root, "Empty"));
        var service = new FlattenFolderLayer(new RecoveryStore(TestMediaFixture.NewFolder()));
        var model = new FlattenViewModel([root], service);
        await model.RefreshAsync();
        Assert.Equal(2, model.Selection.SelectedCount);
        Assert.False(model.IsBusy);

        model.Levels = 2;
        Assert.Null(model.BuildSubmission());
        await model.PendingPreview;
        Assert.Equal(3, model.Selection.SelectedCount);
        var branch = Assert.Single(model.Tree, node => node.Detail == "Disc 1");
        var audioRows = Assert.Single(branch.Children).Children;
        Assert.Same(audioRows[0].Approval, audioRows[1].Approval);
        Assert.Contains(Path.Combine(root, "First.mp3"), Assert.Single(audioRows, row => row.Detail == audio).Tooltip);
        branch.ToggleApprovalCommand.Execute(null);

        Assert.Equal(1, model.Selection.SelectedCount);
        Assert.Equal(new[] { Path.Combine(root, "Disc 2", "Tracks Two"), Path.Combine(root, "Disc 2") }, model.FoldersToRemove);
        var submission = model.BuildSubmission()!;
        var result = await service.ApplyPreviewAsync(submission.Plan, submission.SelectedGroups);

        Assert.Equal(3, result.Succeeded);
        Assert.True(File.Exists(audio));
        Assert.True(File.Exists(graphics));
        Assert.True(Directory.Exists(Path.Combine(root, "Empty")));
        Assert.False(Directory.Exists(Path.Combine(root, "Disc 2")));
        Assert.True(File.Exists(Path.Combine(root, "Second.zip")));
    }

    [Fact]
    public async Task OccupiedDuplicateAndProtectedItemsAreSkippedWithoutBlockingAnIndependentMove()
    {
        string root = TestMediaFixture.NewFolder();
        Write(root, "song.flac");
        string audio = Write(root, "One/song.mp3");
        string graphics = Write(root, "One/song.cdg");
        string duplicate1 = Write(root, "One/duplicate.zip");
        string duplicate2 = Write(root, "Two/duplicate.zip");
        string protectedFile = Write(root, "Three/Damaged/keep.zip");
        Write(root, "Four/ready.zip");
        var service = new FlattenFolderLayer(new RecoveryStore(TestMediaFixture.NewFolder()));
        var plan = await service.PreviewPlanAsync([root], null);

        Assert.Single(plan.Moves);
        Assert.Equal(5, plan.Issues.Count);
        Assert.All(plan.Issues, issue => Assert.Equal(ConversionStatus.Skipped, issue.Status));
        Assert.Equal(Path.Combine(root, "Four"), Assert.Single(plan.FoldersToRemove(SelectAll(plan))));
        var result = await service.ApplyPreviewAsync(plan, SelectAll(plan));

        Assert.Equal(2, result.Succeeded);
        Assert.Equal(5, result.Skipped);
        Assert.All(new[] { audio, graphics, duplicate1, duplicate2, protectedFile }, path => Assert.True(File.Exists(path)));
        Assert.True(File.Exists(Path.Combine(root, "ready.zip")));
    }

    [Fact]
    public async Task ANewSourceCompanionLeavesTheAffectedGroupInPlace()
    {
        string root = TestMediaFixture.NewFolder();
        string audio = Write(root, "Disc/song.mp3");
        Write(root, "Other/ready.zip");
        var service = new FlattenFolderLayer(new RecoveryStore(TestMediaFixture.NewFolder()));
        var plan = await service.PreviewPlanAsync([root], 1);
        string graphics = Write(root, "Disc/song.cdg");

        var result = await service.ApplyPreviewAsync(plan, SelectAll(plan));

        Assert.Contains(result.Files, item => item.Source == audio && item.Status == ConversionStatus.Skipped &&
            item.Message.Contains("different set of companion files", StringComparison.Ordinal));
        Assert.True(File.Exists(audio));
        Assert.True(File.Exists(graphics));
        Assert.True(File.Exists(Path.Combine(root, "ready.zip")));
    }

    [Fact]
    public async Task RecoveryUsesApprovedFixedDepthMovesAndCleanup()
    {
        string root = TestMediaFixture.NewFolder();
        Write(root, "First/Disc/first.zip");
        string second = Write(root, "Second/Disc/second.zip");
        string excluded = Write(root, "Third/Disc/keep.zip");
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var service = new FlattenFolderLayer(store);
        var plan = await service.PreviewPlanAsync([root], 2);
        var selected = plan.Moves.Where(move => move.Source != excluded).Select(move => move.Group).ToHashSet();
        var progress = new SynchronousProgress<ConversionProgress>(update =>
        {
            if (update.ActivitySource == second) throw new InvalidOperationException("Interrupted before publication.");
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyPreviewAsync(plan, selected, progress));
        Assert.True(File.Exists(Path.Combine(root, "first.zip")));
        var job = Assert.Single(store.Find());
        var result = WorkflowMoves.Resume(store, job, null, TestContext.Current.CancellationToken);

        Assert.Equal(6, result.Succeeded);
        Assert.True(File.Exists(Path.Combine(root, "second.zip")));
        Assert.True(File.Exists(excluded));
        Assert.False(Directory.Exists(Path.Combine(root, "First")));
        Assert.False(Directory.Exists(Path.Combine(root, "Second")));
        Assert.Empty(store.Find());
    }

    private static HashSet<string> SelectAll(FlattenPreviewPlan plan) => plan.Moves.Select(move => move.Group).ToHashSet();

    private static string Write(string root, string relative)
    {
        string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "media");
        return path;
    }
}
