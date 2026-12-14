using System.IO.Compression;
using KaraokeToolkit.App.Features.Main;
using KaraokeToolkit.App.Features.FilenameRename;
using KaraokeToolkit.Core.Naming;

namespace KaraokeToolkit.Tests.App.Main;

public class FilenameRenameWorkflowTests
{
    [Fact]
    public async Task CleanupPreviewsZipMembersAndResetRestoresDefaults()
    {
        string source = Path.Combine(TestMediaFixture.NewFolder(), "abc123_my_song.zip");
        using (var zip = ZipFile.Open(source, ZipArchiveMode.Create))
        {
            zip.CreateEntry("old.mp3");
            zip.CreateEntry("old.cdg");
        }
        var preview = new FilenameRenameViewModel([source], false, [], cleanup: new());
        await preview.RefreshAsync();
        var row = Assert.Single(preview.Changes);
        Assert.False(row.HasZipChanges);
        Assert.Equal("ABC123 My Song.zip", row.DestinationName);
        Assert.Equal("ABC123 My S", row.Highlight.Changed);
        Assert.Equal("ong.zip", row.Highlight.Suffix);
        preview.Cleanup.RenameZipMembers = true;
        await preview.PendingPreview;
        Assert.True(Assert.Single(preview.Changes).HasZipChanges);
        preview.Cleanup.ResetCommand.Execute(null);
        await preview.PendingPreview;
        Assert.False(preview.BuildSubmission()!.Request.RenameZipMembers);
    }

    [Fact]
    public async Task CleanupRefreshesPairSelectionAndRemembersAppliedRules()
    {
        string root = TestMediaFixture.NewFolder();
        string settings = Path.Combine(TestMediaFixture.NewFolder(), "settings.xml");
        string audio = Path.Combine(root, "abc123-01_ABBA__song.MP3");
        File.WriteAllText(audio, "audio");
        File.WriteAllText(Path.ChangeExtension(audio, ".cdg"), "graphics");
        string sibling = Path.Combine(root, "leave_alone.bin");
        File.WriteAllText(sibling, "other");
        string folder = TestMediaFixture.NewFolder();
        string excluded = Path.Combine(folder, "abc2_other.zip");
        File.WriteAllText(excluded, "zip");
        var model = new MainViewModel(settings);
        model.SelectedOperation = model.Operations.Single(item => item.Action == Core.Execution.OperationId.CleanUpFilenames);
        Assert.True(model.CanChooseFiles);
        model.SetInputs([audio, folder]);
        model.ConfigureFilenameRenameAsync = async preview =>
        {
            Assert.True(preview.IsCleanup);
            await preview.RefreshAsync();
            Assert.Equal(3, preview.Changes.Count);
            preview.Changes.Single(row => row.Item.Source == excluded).Approval!.Included = false;
            preview.Cleanup.PreserveUppercase = true;
            Assert.Null(preview.BuildSubmission());
            await preview.PendingPreview;
            var pair = preview.Changes.Where(row => row.Item.Source != excluded).ToArray();
            Assert.Same(pair[0].Approval, pair[1].Approval);
            Assert.Contains(pair, row => row.DestinationName == "ABC123-01 ABBA Song.mp3");
            return preview.BuildSubmission();
        };
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal(RunStatus.Success, model.StatusOutcome);
        Assert.Equal("audio", File.ReadAllText(Path.Combine(root, "ABC123-01 ABBA Song.mp3")));
        Assert.Equal("graphics", File.ReadAllText(Path.Combine(root, "ABC123-01 ABBA Song.cdg")));
        Assert.True(File.Exists(sibling));
        Assert.True(File.Exists(excluded));
        Assert.True(new KaraokeToolkit.App.Features.Settings.ApplicationSettingsStore(settings).LoadCleanup().PreserveUppercase);
    }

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
        var operation = model.Operations.Single(item => item.Definition.Operation == KaraokeToolkit.Core.Execution.OperationId.RenameByPattern);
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
