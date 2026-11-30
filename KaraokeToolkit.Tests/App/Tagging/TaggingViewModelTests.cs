using KaraokeToolkit.App.Features.Main;
using KaraokeToolkit.App.Features.Settings;
using KaraokeToolkit.App.Features.Tagging;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Naming;
using KaraokeToolkit.Core.Tagging;
using KaraokeToolkit.Tests.Tagging;

namespace KaraokeToolkit.Tests.App.Tagging;

public class TaggingViewModelTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelledOrFailedTaggingDialogLeavesTheScreenUsable(bool fail)
    {
        string folder = TestMediaFixture.NewFolder();
        var model = new MainViewModel(Path.Combine(TestMediaFixture.NewFolder(), "settings.xml"));
        model.SelectedOperation = model.Operations.Single(operation => operation.IsTagging);
        model.SetInputs([folder]);
        model.ConfigureTaggingAsync = _ => fail
            ? Task.FromException<TaggingRequest?>(new IOException("Dialog failed"))
            : Task.FromResult<TaggingRequest?>(null);

        await model.StartCommand.ExecuteAsync(null);

        Assert.False(model.IsBusy);
        Assert.False(model.IsRecoveryMode);
        Assert.False(model.ShowProgress);
        Assert.Null(model.LastReport);
        Assert.True(model.CanStart);
        if (fail) Assert.Contains("Dialog failed", model.Status);

        model.SelectedOperation = model.Operations.Single(operation => operation.IsValidation);
        await model.StartCommand.ExecuteAsync(null);
        Assert.False(model.IsBusy);
        Assert.Equal("Validation Report", model.LastReport!.ReportType);
    }

    [Fact]
    public void NewProfileOffersAllPresetsAndSelectsTheTaggingDefault()
    {
        var store = new ApplicationSettingsStore(Path.Combine(TestMediaFixture.NewFolder(), "settings.xml"));

        Assert.Equal(KaraokeFilenamePattern.Presets, store.LoadTaggingPatterns());
        Assert.Equal(FilenameTagPattern.Default, store.LoadLastTaggingPattern());
    }

    [Fact]
    public void PatternHistoryIsUniquePersistentAndSurvivesOtherSettingsSaves()
    {
        string filename = Path.Combine(TestMediaFixture.NewFolder(), "settings.xml");
        const string custom = "%DISC%. %ARTIST% - %TITLE%";
        const string savedPreset = "%TITLE% - %ARTIST% - %DISC%-%TRACK%";
        var store = new ApplicationSettingsStore(filename);
        store.Save(new(), taggingPatterns: [FilenameTagPattern.Default, custom, savedPreset, custom],
            lastTaggingPattern: custom);
        store.Save(new() { AudioBitrate = 192 }, theme: ApplicationTheme.Dark);
        var reopened = new ApplicationSettingsStore(filename);
        Assert.Equal(KaraokeFilenamePattern.Presets.Append(custom), reopened.LoadTaggingPatterns());
        Assert.Equal(custom, reopened.LoadLastTaggingPattern());
        Assert.Equal(192, reopened.Load().AudioBitrate);
        Assert.Equal(ApplicationTheme.Dark, reopened.LoadTheme());
    }

    [Fact]
    public async Task EditingPatternReusesReadMediaAndFieldCorrectionsAreValidated()
    {
        string path = await KaraokeTaggingTests.CreateMedia(".wav");
        var model = new TaggingViewModel([Path.GetDirectoryName(path)!], false, [FilenameTagPattern.Default], FilenameTagPattern.Default);
        await model.PreviewAsync();
        Assert.True(model.CanApply);
        var row = Assert.Single(model.Rows);
        Assert.False(model.HasEdits);
        row.Artist = "Corrected artist"; row.Track = "bad";
        Assert.True(model.HasEdits);
        Assert.Null(model.BuildRequest()); Assert.Contains("0 or greater", model.Status);
        row.Track = "7";
        var request = model.BuildRequest()!;
        Assert.Equal("Corrected artist", request.Files[0].Tags!.Artist); Assert.Equal(7u, request.Files[0].Tags!.Track);
        Assert.Equal(row.Preview.SourceHash, request.Files[0].SourceHash);
        row.Track = "0000";
        Assert.Equal(0u, model.BuildRequest()!.Files[0].Tags!.Track);
        string newPath = Path.Combine(Path.GetDirectoryName(path)!, "Another song.wav");
        File.Move(path, newPath);
        File.Move(Path.ChangeExtension(path, ".cdg"), Path.ChangeExtension(newPath, ".cdg"));
        model.Pattern = "%TITLE%";
        Assert.False(model.CanApply);
        Assert.Same(row, Assert.Single(model.Rows));
        await model.PendingPreview;
        Assert.True(model.CanApply);
        Assert.Equal(path, Assert.Single(model.Rows).Path);
        Assert.Equal(row.Preview.SourceHash, model.BuildRequest()!.Files[0].SourceHash);
        await model.PreviewAsync();
        Assert.True(model.CanApply);
        Assert.Equal(newPath, Assert.Single(model.Rows).Path);
        Assert.Null(model.BuildRequest()!.Files[0].Tags!.Album);
        row = Assert.Single(model.Rows);
        int applyChanges = 0;
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(TaggingViewModel.CanApply)) applyChanges++;
        };
        row.Approval!.Included = false;
        Assert.False(model.CanApply);
        Assert.Null(model.BuildRequest()); Assert.Contains("Select at least", model.Status);
        row.Approval.Included = true;
        Assert.True(model.CanApply);
        Assert.Equal(2, applyChanges);
        model.Selection.ToggleAllCommand.Execute(null);
        Assert.False(row.Approval.Included);
        Assert.False(model.CanApply);
        model.Selection.ToggleAllCommand.Execute(null);
        Assert.True(row.Approval.Included);
        Assert.True(model.CanApply);
    }

    [Fact]
    public async Task TaggingSubmitsApprovedRowsAndKeepsIssueReasons()
    {
        string first = await KaraokeTaggingTests.CreateMedia(".wav");
        string folder = Path.GetDirectoryName(first)!;
        string second = Path.Combine(folder, "ABC-02 - Artist - Second.wav");
        string unmatched = Path.Combine(folder, "Unmatched.wav");
        File.Copy(first, second);
        File.Copy(first, unmatched);
        var model = new TaggingViewModel([folder], false, [FilenameTagPattern.Default], FilenameTagPattern.Default);
        await model.PreviewAsync();

        Assert.True(model.Selection.AllIncluded);
        Assert.Equal(2, model.Rows.Count);
        Assert.Equal(unmatched, Assert.Single(model.Issues).Path);
        Assert.Single(model.Rows, row => row.Path == second).Approval!.Included = false;
        Assert.Null(model.Selection.AllIncluded);

        var request = model.BuildRequest()!;
        Assert.Equal(first, Assert.Single(request.Files, item => item.CanApply).Path);
        Assert.Equal(unmatched, Assert.Single(request.Files, item => !item.CanApply).Path);
    }

    [Fact]
    public async Task StartRoutesTaggingAndMediaSelectionsDoNotSuggestConversion()
    {
        string path = await KaraokeTaggingTests.CreateMedia(".mp4");
        var model = new MainViewModel(Path.Combine(TestMediaFixture.NewFolder(), "settings.xml"));
        model.SelectedOperation = model.Operations.Single(o => o.IsTagging);
        Assert.False(model.SelectedOperation.IsValidation);
        model.SetInputs([path]); Assert.True(model.SelectedOperation.IsTagging);
        Assert.True(model.CanChooseFiles); Assert.True(model.CanStart);
        bool called = false;
        model.ConfigureTaggingAsync = async dialog => { called = true; await dialog.PreviewAsync(); return dialog.BuildRequest(); };
        await model.StartCommand.ExecuteAsync(null);
        Assert.True(called); Assert.False(model.IsBusy); Assert.False(model.CanStart); Assert.True(model.ShowProgress);
        Assert.Equal("Tagging Report", model.LastReport!.ReportType);
        Assert.Contains("1 updated", model.Status);
    }
}
