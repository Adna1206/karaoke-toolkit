using System.IO.Compression;
using KaraokeToolkit.App.Features.DiscGrouping;
using KaraokeToolkit.App.Features.Main;

namespace KaraokeToolkit.Tests.App.Main;

public class DiscGroupingWorkflowTests
{
    [Fact]
    public async Task SiblingDestinationsKeepTheirDiscGroupsAndSelectionsIndependent()
    {
        string root = TestMediaFixture.NewFolder();
        string first = Directory.CreateDirectory(Path.Combine(root, "First")).FullName;
        string second = Directory.CreateDirectory(Path.Combine(root, "Second")).FullName;
        const string name = "ABC1234-01 - Artist - Song.bin";
        File.WriteAllText(Path.Combine(first, name), "first");
        File.WriteAllText(Path.Combine(second, name), "second");
        var preview = new DiscGroupingViewModel([first, second], false);
        await preview.RefreshAsync();

        Assert.Equal(["First", "Second"], preview.Tree.Select(node => node.Detail));
        Assert.Equal(Path.Combine(first, "ABC1234", name), Assert.Single(Assert.Single(preview.Tree[0].Children).Children).Destination);
        preview.Tree[0].ToggleApprovalCommand.Execute(null);
        var item = Assert.Single(preview.BuildSubmission()!.Plan.Items);
        Assert.Equal(Path.Combine(second, name), item.Source);
        Assert.Equal(Path.Combine(second, "ABC1234", name), item.Destination);
    }

    [Fact]
    public async Task ClearingZipMemberOptionRemovesEntryChangesFromThePreview()
    {
        string source = Path.Combine(TestMediaFixture.NewFolder(), "ABC-1234-01 - Artist - Song.zip");
        using (var zip = ZipFile.Open(source, ZipArchiveMode.Create))
        {
            zip.CreateEntry("track.mp3");
            zip.CreateEntry("track.cdg");
        }
        var preview = new DiscGroupingViewModel([source], false) { NormalizeFiles = true };
        await preview.RefreshAsync();

        Assert.True(preview.RenameZipMembers);
        var first = Assert.Single(preview.BuildSubmission()!.Plan.Items);
        Assert.Equal(2, first.ZipMembers.Count);

        preview.RenameZipMembers = false;
        Assert.Null(preview.BuildSubmission());
        await preview.PendingPreview;

        var submission = Assert.IsType<DiscGroupingSubmission>(preview.BuildSubmission());
        Assert.False(submission.Request.RenameZipMembers);
        var updated = Assert.Single(submission.Plan.Items);
        Assert.Empty(updated.ZipMembers);
        Assert.Equal(first.Destination, updated.Destination);
    }

    [Fact]
    public async Task StartAppliesOnlyTheCheckedDiscGroupingPreview()
    {
        string root = TestMediaFixture.NewFolder();
        string audio = Write("Abc-1234-01 - Artist - Song.mp3");
        string graphics = Write("Abc-1234-01 - Artist - Song.cdg");
        string other = Write("Abc-1234-02 - Artist - Second.bin");
        var model = new MainViewModel(Path.Combine(TestMediaFixture.NewFolder(), "settings.xml"));
        var operation = Assert.Single(model.Operations, item => item.IsDiscGrouping);
        model.SelectedOperation = operation;
        model.SetInputs([audio, other]);
        Assert.Same(operation, model.SelectedOperation);

        model.ConfigureDiscGroupingAsync = async preview =>
        {
            await preview.RefreshAsync();
            Assert.True(preview.NormalizeFolders);
            Assert.False(preview.NormalizeFiles);
            Assert.False(preview.UppercaseDisc);
            var folder = Assert.Single(preview.Tree);
            Assert.Same(Assert.Single(folder.Children, item => item.Detail == audio).Approval,
                Assert.Single(folder.Children, item => item.Detail == graphics).Approval);
            Assert.Single(folder.Children, item => item.Detail == other).ToggleApprovalCommand.Execute(null);
            preview.NormalizeFolders = false;
            Assert.False(preview.CanUppercaseDisc);
            preview.NormalizeFiles = true;
            Assert.True(preview.CanUppercaseDisc);
            await preview.PendingPreview;
            preview.UppercaseDisc = true;
            Assert.Null(preview.BuildSubmission());
            await preview.PendingPreview;
            return preview.BuildSubmission();
        };

        await model.StartCommand.ExecuteAsync(null);

        Assert.Equal(RunStatus.Success, model.StatusOutcome);
        Assert.Equal("File Organization Report", model.LastReport?.ReportType);
        Assert.True(File.Exists(other));
        Assert.False(File.Exists(audio));
        Assert.False(File.Exists(graphics));
        string bucket = Assert.Single(Directory.GetDirectories(root));
        Assert.Equal("Abc-1234", Path.GetFileName(bucket));
        Assert.Equal("media", File.ReadAllText(Path.Combine(bucket, "ABC1234-01 - Artist - Song.mp3")));
        Assert.Equal("media", File.ReadAllText(Path.Combine(bucket, "ABC1234-01 - Artist - Song.cdg")));

        string Write(string name)
        {
            string path = Path.Combine(root, name);
            File.WriteAllText(path, "media");
            return path;
        }
    }
}
