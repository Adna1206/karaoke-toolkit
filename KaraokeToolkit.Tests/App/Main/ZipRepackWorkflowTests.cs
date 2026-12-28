using System.IO.Compression;
using KaraokeToolkit.App.Features.Main;
using KaraokeToolkit.App.Features.ZipRepack;
using KaraokeToolkit.Core.Execution;

namespace KaraokeToolkit.Tests.App.Main;

public class ZipRepackWorkflowTests
{
    private static string Seed(string folder, string name)
    {
        string path = Path.Combine(folder, name + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        zip.CreateEntry("music/audio.MP3");
        zip.CreateEntry("music/lyrics.cdg");
        zip.CreateEntry("cover.jpg");
        return path;
    }

    [Fact]
    public async Task StartRepacksOnlyApprovedZipsAndKeepsRunSettingsLocal()
    {
        string folder = TestMediaFixture.NewFolder();
        string source = Seed(folder, "ABC"), excluded = Seed(folder, "DEF");
        var model = new MainViewModel(Path.Combine(folder, "settings.xml"));
        model.SelectedOperation = model.Operations.Single(op => op.Action == OperationId.RepackZip);
        model.SetInputs([folder]);
        string[] expected = [];
        model.ConfigureZipRepackAsync = async preview =>
        {
            await preview.RefreshAsync();
            Assert.True(preview.Settings.DeleteOriginals);
            Assert.True(preview.Settings.RenameRepackMembers);
            Assert.Equal("music/ABC.MP3", preview.Rows.Single(row => row.Source == source).Members.First().Destination);
            preview.Rows.Single(row => row.Source == excluded).Approval!.Included = false;
            preview.Settings.RenameRepackMembers = false;
            await preview.PendingPreview;
            Assert.All(preview.Rows.SelectMany(row => row.Members), member => Assert.Equal(member.Source, member.Destination));
            preview.Settings.RenameRepackMembers = true;
            preview.Settings.DeleteOriginals = false;
            await preview.PendingPreview;
            expected = preview.Rows.Single(row => row.Source == source).Members.Select(member => member.Destination).ToArray();
            return await preview.BuildSubmissionAsync();
        };
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal(["music/ABC (repacked).MP3", "music/ABC (repacked).cdg", "cover.jpg"], expected);
        Assert.True(model.Options.DeleteOldFiles);
        Assert.True(File.Exists(source));
        Assert.False(File.Exists(Path.Combine(folder, "DEF (repacked).zip")));
        using var copy = ZipFile.OpenRead(Path.Combine(folder, "ABC (repacked).zip"));
        Assert.Equal(expected, copy.Entries.Select(entry => entry.FullName));
    }

    [Fact]
    public async Task PreviewIsolatesBrokenZipsAndRequiresRefreshForChangedInputs()
    {
        string folder = TestMediaFixture.NewFolder();
        string source = Seed(folder, "ABC");
        File.WriteAllText(Path.Combine(folder, "broken.zip"), "invalid");
        var preview = new ZipRepackViewModel([folder], new());
        await preview.RefreshAsync();
        Assert.Equal(2, preview.Rows.Length);
        Assert.Single(preview.Rows, row => row.Approval != null);
        File.AppendAllText(source, "changed");
        Assert.Null(await preview.BuildSubmissionAsync());
        Assert.Contains("Refresh", preview.Status);
    }
}
