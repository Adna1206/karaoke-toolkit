using System.IO.Compression;
using KaraokeToolkit.App.Features.Main;
using KaraokeToolkit.App.Features.FilenameRename;
using KaraokeToolkit.Core.Naming;

namespace KaraokeToolkit.Tests.App.Main;

public class FilenameRenameWorkflowTests
{
    [Fact]
    public async Task CombinedSeparatorOperationPreviewsBothModesAndCanRenameZipMembers()
    {
        string folder = TestMediaFixture.NewFolder();
        string zipPath = Path.Combine(folder, "ABC-001 - Artist - Song.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            zip.CreateEntry("media/old.mp3");
            zip.CreateEntry("media/old.cdg");
            zip.CreateEntry("cover.jpg");
        }
        var model = new MainViewModel(Path.Combine(TestMediaFixture.NewFolder(), "settings.xml"));
        var operation = Assert.Single(model.Operations, item => item.IsTrackIdSeparator);
        model.SelectedOperation = operation;
        model.SetInputs([folder]);
        Assert.Same(operation, model.SelectedOperation);
        model.ConfigureFilenameRenameAsync = async preview =>
        {
            await preview.RefreshAsync();
            Assert.True(preview.IsTrackIdSeparator);
            Assert.False(preview.RenameZipMembers);
            Assert.Empty(preview.Changes);
            preview.SeparatorModeIndex = 1;
            await preview.PendingPreview;
            Assert.False(Assert.Single(preview.Changes).HasZipChanges);
            preview.RenameZipMembers = true;
            await preview.PendingPreview;
            Assert.True(Assert.Single(preview.Changes).HasZipChanges);
            return preview.BuildSubmission();
        };

        await model.StartCommand.ExecuteAsync(null);

        Assert.Equal(RunStatus.Success, model.StatusOutcome);
        Assert.False(File.Exists(zipPath));
        using var result = ZipFile.OpenRead(Path.Combine(folder, "ABC001 - Artist - Song.zip"));
        Assert.NotNull(result.GetEntry("media/ABC001 - Artist - Song.mp3"));
        Assert.NotNull(result.GetEntry("media/ABC001 - Artist - Song.cdg"));
        Assert.NotNull(result.GetEntry("cover.jpg"));
    }

    [Fact]
    public async Task ZipMemberToggleRefreshesThePreviewAndStartsOffForEachRun()
    {
        string source = Path.Combine(TestMediaFixture.NewFolder(), "ABC-02 - Artist - Song.zip");
        using (var zip = ZipFile.Open(source, ZipArchiveMode.Create))
        {
            zip.CreateEntry("audio/song.mp3");
            zip.CreateEntry("graphics/song.cdg");
        }
        var preview = new FilenameRenameViewModel([source], false, KaraokeFilenamePattern.Presets)
        {
            DestinationPattern = "%TITLE% - %ARTIST%"
        };
        await preview.RefreshAsync();
        Assert.False(preview.RenameZipMembers);
        Assert.False(Assert.Single(preview.Changes).HasZipChanges);

        preview.RenameZipMembers = true;
        Assert.Null(preview.BuildSubmission());
        await preview.PendingPreview;
        Assert.True(preview.BuildSubmission()!.Request.RenameZipMembers);
        var row = Assert.Single(preview.Changes);
        Assert.True(row.HasZipChanges);
        Assert.Equal("audio/song.mp3\ngraphics/song.cdg", row.CurrentZipNames);
        Assert.Equal("audio/Song - Artist.mp3\ngraphics/Song - Artist.cdg", row.NewZipNames);

        preview.RenameZipMembers = false;
        await preview.PendingPreview;
        Assert.False(Assert.Single(preview.Changes).HasZipChanges);
        Assert.False(new FilenameRenameViewModel([source], false, KaraokeFilenamePattern.Presets).RenameZipMembers);
    }

    [Fact]
    public async Task PreviewShowsOccupiedDestinationsAsSkippedAndRefreshesTheFolderScan()
    {
        string folder = TestMediaFixture.NewFolder();
        string ready = Write("ABC 20-02 Song - Artist.zip");
        string conflict = Write("ABC 20-03 Other Song - Artist.zip");
        string skipped = Write("Unrecognized.zip");
        string occupied = Write("ABC20-03 - Artist - Other Song.zip");
        var preview = new FilenameRenameViewModel([ready, conflict, skipped], false, KaraokeFilenamePattern.Presets)
        {
            SourcePattern = "%DISC%-%TRACK% %TITLE% - %ARTIST%"
        };

        Assert.True(preview.RemoveDiscWhitespace);
        await preview.RefreshAsync();

        var change = Assert.Single(preview.Changes);
        Assert.Equal("ABC 20-02 Song - Artist.zip", change.SourceName);
        Assert.Equal("ABC20-02 - Artist - Song.zip", change.DestinationName);
        Assert.Collection(preview.Issues,
            row =>
            {
                Assert.Equal("ABC 20-03 Other Song - Artist.zip", row.SourceName);
                Assert.Contains("destination name is already in use", row.Item.Issue);
            },
            row => Assert.Equal("Unrecognized.zip", row.SourceName));
        Assert.True(preview.HasIssues);
        Assert.True(preview.CanApply);
        Assert.Equal("1 ready · 2 skipped", preview.Status);

        File.Delete(occupied);
        preview.RemoveDiscWhitespace = false;
        Assert.False(preview.CanApply);
        Assert.Same(change, Assert.Single(preview.Changes));
        await preview.PendingPreview;
        Assert.Contains(preview.Changes, row => row.DestinationName == "ABC 20-02 - Artist - Song.zip");
        Assert.Single(preview.Issues);
        Assert.True(preview.CanApply);

        preview.RemoveDiscWhitespace = true;
        await preview.PendingPreview;
        Assert.Contains(preview.Issues, row => row.Item.Source == conflict && row.Item.Issue!.Contains("already in use"));
        Assert.True(preview.CanApply);
        await preview.RefreshAsync();
        Assert.Equal(2, preview.Changes.Count);
        Assert.Single(preview.Issues);
        Assert.True(preview.CanApply);

        string Write(string name)
        {
            string path = Path.Combine(folder, name);
            File.WriteAllText(path, "media");
            return path;
        }
    }

    [Fact]
    public async Task StartUpdatesTheRenamePreviewAfterEdits()
    {
        string folder = TestMediaFixture.NewFolder();
        string source = Path.Combine(folder, "ABC 20-02 Song - Artist.zip");
        File.WriteAllText(source, "media");
        var model = new MainViewModel(Path.Combine(TestMediaFixture.NewFolder(), "settings.xml"));
        var operation = model.Operations.Single(item => item.IsFilenameRename);
        model.SelectedOperation = operation;
        model.SetInputs([source]);
        Assert.Same(operation, model.SelectedOperation);

        bool updatedPreview = false;
        model.ConfigureFilenameRenameAsync = async preview =>
        {
            preview.SourcePattern = "%DISC%-%TRACK% %TITLE% - %ARTIST%";
            await preview.RefreshAsync();
            preview.RemoveDiscWhitespace = false;
            await preview.PendingPreview;
            updatedPreview = Assert.Single(preview.Changes).DestinationName == "ABC 20-02 - Artist - Song.zip";
            preview.DestinationPattern = "%INVALID%";
            var superseded = preview.PendingPreview;
            preview.DestinationPattern = KaraokeFilenamePattern.DiscIdTrackArtistTitle;
            preview.RemoveDiscWhitespace = true;
            Assert.Null(preview.BuildSubmission());
            await Task.WhenAll(superseded, preview.PendingPreview);
            return preview.BuildSubmission();
        };
        await model.StartCommand.ExecuteAsync(null);

        Assert.True(updatedPreview);
        Assert.Equal("Filename Rename Report", model.LastReport?.ReportType);
        Assert.Equal("media", File.ReadAllText(Path.Combine(folder, "ABC20-02 - Artist - Song.zip")));
        Assert.False(File.Exists(source));
    }
}
