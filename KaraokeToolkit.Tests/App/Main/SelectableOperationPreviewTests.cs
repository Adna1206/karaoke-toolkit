using KaraokeToolkit.App.Features.AlphabeticalGrouping;
using KaraokeToolkit.App.Features.FilenameRename;
using KaraokeToolkit.App.Features.TrackGrouping;
using KaraokeToolkit.App.Shared.Previews;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.Naming;
using KaraokeToolkit.Core.FileOperations.AlphabeticalGrouping;

namespace KaraokeToolkit.Tests.App.Main;

public class SelectableOperationPreviewTests
{
    [Fact]
    public async Task RenameHeaderTogglesAllAndCompanionsShareApprovalAcrossRefresh()
    {
        string folder = TestMediaFixture.NewFolder();
        string audio = Write(folder, "ABC-01 - Artist - Pair.mp3");
        string graphics = Write(folder, "ABC-01 - Artist - Pair.cdg");
        string zip = Write(folder, "ABC-02 - Artist - Archive.zip");
        string unmatched = Write(folder, "Unmatched.zip");
        var model = new FilenameRenameViewModel([folder], false, KaraokeFilenamePattern.Presets)
        {
            DestinationPattern = "%TITLE%"
        };
        await model.RefreshAsync();
        Assert.True(model.Selection.AllIncluded);
        Assert.Equal(3, model.Selection.SelectedCount);
        var pair = model.Changes.Where(row => row.Item.Source == audio || row.Item.Source == graphics).ToArray();
        Assert.Equal(2, pair.Length);
        Assert.Same(pair[0].Approval, pair[1].Approval);

        pair[0].Approval!.Included = false;
        Assert.Null(model.Selection.AllIncluded);
        Assert.Equal(1, model.Selection.SelectedCount);
        Assert.Equal(new[] { zip, unmatched }, model.BuildSubmission()!.Plan.Items.Select(item => item.Source));
        await model.RefreshAsync();
        Assert.Null(model.Selection.AllIncluded);
        Assert.All(model.Changes.Where(row => row.Item.Source != zip), row => Assert.False(row.Approval!.Included));

        model.Selection.ToggleAllCommand.Execute(null);
        Assert.True(model.Selection.AllIncluded);
        model.Selection.ToggleAllCommand.Execute(null);
        Assert.False(model.Selection.AllIncluded);
        Assert.False(model.CanApply);
        Assert.Null(model.BuildSubmission());
    }

    [Fact]
    public async Task AlphabeticalGroupingSubmitsTheSelectedGroups()
    {
        string folder = TestMediaFixture.NewFolder();
        string audio = Write(folder, "Example.mp3");
        string graphics = Write(folder, "Example.cdg");
        string zip = Write(folder, "Separate.zip");
        var model = new AlphabeticalGroupingViewModel([folder], false, new AlphabeticalOrganizer());
        await model.RefreshAsync();

        var bucket = Assert.Single(model.Tree, node => node.Detail == "E");
        var audioRow = Assert.Single(bucket.Children, row => row.Detail == audio);
        Assert.Same(audioRow.Approval, Assert.Single(bucket.Children, row => row.Detail == graphics).Approval);
        Assert.Contains(Path.Combine(folder, "E", "Example.mp3"), audioRow.Tooltip);
        model.ToggleTreeExpansionCommand.Execute(null);
        Assert.True(bucket.IsExpanded);
        bucket.ToggleApprovalCommand.Execute(null);
        Assert.False(bucket.ApprovalState);
        Assert.Null(model.Selection.AllIncluded);

        var approved = model.BuildSubmission();
        Assert.NotNull(approved);
        Assert.Equal(zip, Assert.Single(approved.Plan.Items).Source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AlphabeticalGroupingKeepsTheSameLetterSeparateUnderEachDestinationRoot(bool shareParent)
    {
        string firstParent = TestMediaFixture.NewFolder();
        string secondParent = shareParent ? firstParent : TestMediaFixture.NewFolder();
        string first = Directory.CreateDirectory(Path.Combine(firstParent, "First")).FullName;
        string second = Directory.CreateDirectory(Path.Combine(secondParent, "Second")).FullName;
        string firstFolder = Directory.CreateDirectory(Path.Combine(first, "Albums")).FullName;
        string secondFolder = Directory.CreateDirectory(Path.Combine(second, "Albums")).FullName;
        var model = new AlphabeticalGroupingViewModel([first, second], false, new AlphabeticalOrganizer())
        {
            ScopeIndex = (int)AlphabeticalOrganizeScope.Folders
        };
        await model.RefreshAsync();

        Assert.Equal(2, model.Tree.Count);
        var firstRoot = Assert.Single(model.Tree, node => node.Detail == (shareParent ? "First" : first));
        var secondRoot = Assert.Single(model.Tree, node => node.Detail == (shareParent ? "Second" : second));
        Assert.Equal(firstFolder, Assert.Single(Leaves([firstRoot])).Detail);
        var secondLeaf = Assert.Single(Leaves([secondRoot]));
        Assert.Equal("Albums (whole folder)", secondLeaf.Label);
        Assert.Contains(Path.Combine(second, "A", "Albums"), secondLeaf.Tooltip);

        Assert.Single(firstRoot.Children).ToggleApprovalCommand.Execute(null);
        Assert.False(firstRoot.ApprovalState);
        Assert.True(secondRoot.ApprovalState);
        var approved = Assert.Single(model.BuildSubmission()!.Plan.Items);
        Assert.Equal(secondFolder, approved.Source);
        Assert.Equal(Path.Combine(second, "A", "Albums"), approved.Destination);
    }

    [Fact]
    public async Task OccupiedGroupingDestinationSkipsThePairAndAllowsOtherTracks()
    {
        string folder = TestMediaFixture.NewFolder();
        Write(folder, "ABC-001.mp3");
        Write(folder, "ABC-001.cdg");
        string ready = Write(folder, "ABC-002.zip");
        string destination = Directory.CreateDirectory(Path.Combine(folder, "ABC-0xx")).FullName;
        Write(destination, "ABC-001.cdg");
        var preview = new TrackGroupingViewModel([folder]);
        await preview.PreviewAsync(refresh: true);
        Assert.True(preview.CanApply);
        Assert.Equal(ready, Assert.Single(preview.GetSubmission()!.Plan.Items).Source);
        Assert.Equal(2, preview.Issues.Count);
    }

    [Fact]
    public async Task TrackGroupingTreeAndSubmissionUseTheSameGroupSelection()
    {
        string folder = TestMediaFixture.NewFolder();
        string audio = Write(folder, "ABC-001 - Artist - Pair.mp3");
        string graphics = Write(folder, "ABC-001 - Artist - Pair.cdg");
        string zip = Write(folder, "ABC-002 - Artist - Archive.zip");
        var model = new TrackGroupingViewModel([folder]);
        await model.PreviewAsync(refresh: true);

        var items = Leaves(model.Tree).ToArray();
        var pair = Assert.Single(items, node => node.Detail == audio).Approval!;
        Assert.Same(pair, Assert.Single(items, node => node.Detail == graphics).Approval);
        pair.Included = false;
        Assert.Null(model.Selection.AllIncluded);
        Assert.Equal(zip, Assert.Single(model.GetSubmission()!.Plan.Items).Source);
        model.Selection.ToggleAllCommand.Execute(null);
        Assert.Equal(3, model.GetSubmission()!.Plan.Items.Count);
        model.Selection.ToggleAllCommand.Execute(null);
        Assert.Null(model.GetSubmission());
    }

    [Fact]
    public async Task TrackGroupingSelectsNestedBranchesAndKeepsTheirStatesInSync()
    {
        string folder = TestMediaFixture.NewFolder();
        string audio = Write(folder, "ABC-12001 - Artist - Pair.mp3");
        string graphics = Write(folder, "ABC-12001 - Artist - Pair.cdg");
        string sibling = Write(folder, "ABC-12101 - Artist - Archive.zip");
        string separate = Write(folder, "DEF-12001 - Artist - Archive.zip");
        var model = new TrackGroupingViewModel([folder])
        {
            CreateParents = true,
            MaxParentLevels = 1,
            SkipSingleChildParents = false
        };
        await model.PreviewAsync(refresh: true);

        var root = Assert.Single(model.Tree, node => Leaves([node]).Any(leaf => leaf.Detail == audio));
        var branch = Assert.Single(root.Children, node => Leaves([node]).Any(leaf => leaf.Detail == audio));
        Assert.True(root.ApprovalState);
        Assert.True(branch.ApprovalState);
        branch.ToggleApprovalCommand.Execute(null);
        Assert.False(branch.ApprovalState);
        Assert.Null(root.ApprovalState);
        Assert.Null(model.Selection.AllIncluded);
        Assert.All(Leaves([branch]), leaf => Assert.False(leaf.ApprovalState));
        Assert.Equal(new[] { sibling, separate }, model.GetSubmission()!.Plan.Items.Select(item => item.Source));

        root.ToggleApprovalCommand.Execute(null);
        Assert.True(root.ApprovalState);
        Assert.True(model.Selection.AllIncluded);
        root.ToggleApprovalCommand.Execute(null);
        Assert.False(root.ApprovalState);
        Assert.Equal(separate, Assert.Single(model.GetSubmission()!.Plan.Items).Source);

        var audioLeaf = Assert.Single(Leaves([branch]), leaf => leaf.Detail == audio);
        audioLeaf.ToggleApprovalCommand.Execute(null);
        Assert.True(Assert.Single(Leaves([branch]), leaf => leaf.Detail == graphics).ApprovalState);
        Assert.True(branch.ApprovalState);
        Assert.Null(root.ApprovalState);
        await model.PreviewAsync(refresh: true);
        Assert.Equal(3, model.GetSubmission()!.Plan.Items.Count);
        Assert.Null(Assert.Single(model.Tree, node => Leaves([node]).Any(leaf => leaf.Detail == audio)).ApprovalState);

        model.Selection.ToggleAllCommand.Execute(null);
        Assert.All(model.Tree, node => Assert.True(node.ApprovalState));
        model.Selection.ToggleAllCommand.Execute(null);
        Assert.All(model.Tree, node => Assert.False(node.ApprovalState));
        Assert.Null(model.GetSubmission());
    }

    private static IEnumerable<DestinationPreviewNode> Leaves(IEnumerable<DestinationPreviewNode> nodes) =>
        nodes.SelectMany(node => node.Children.Count == 0 ? [node] : Leaves(node.Children));

    private static string Write(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, "media");
        return path;
    }
}
