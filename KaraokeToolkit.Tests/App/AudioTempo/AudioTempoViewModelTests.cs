using System.Globalization;
using System.IO.Compression;
using KaraokeToolkit.App.Features.AudioTempo;
using KaraokeToolkit.App.Features.Main;
using KaraokeToolkit.App.Shared;
using KaraokeToolkit.Core.Audio.Adjustment;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Tests.Benchmarks;

namespace KaraokeToolkit.Tests.App.AudioTempo;

public class AudioTempoViewModelTests
{
    [Fact]
    public async Task ReviewsPairsTogetherAfterPublishingUncontestedTracks()
    {
        string folder = TestMediaFixture.NewFolder();
        string first = WriteTrack(folder, "ABC-001", 1);
        string second = WriteTrack(folder, "ABC-002", 1);
        string third = WriteTrack(folder, "ABC-003", 1);
        string Target(int number, string extension) => Path.Combine(folder, $"ABC-{number:000} (Tempo 110%).{extension}");
        File.WriteAllText(Target(1, "cdg"), "keep");
        File.WriteAllText(Target(2, "wav"), "replace");
        var model = new MainViewModel(Path.Combine(TestMediaFixture.NewFolder(), "settings.xml"));
        model.SelectedOperation = model.Operations.Single(choice => choice.IsAudioTempo);
        model.SetInputs([first, second, third]);
        model.ConfigureAudioTempoAsync = async preview =>
        {
            preview.TempoText = "110";
            preview.DeleteOriginals = true;
            await preview.RefreshAsync();
            return preview.BuildPlan();
        };
        int reviews = 0;
        model.ResolveConflictsAsync = (groups, _) =>
        {
            reviews++;
            Assert.Equal(new[] { first, second }, groups.Select(group => group.Source));
            Assert.True(File.Exists(Target(3, "wav")));
            Assert.False(File.Exists(third));
            Assert.False(File.Exists(Target(1, "wav")));
            Assert.Equal("replace", File.ReadAllText(Target(2, "wav")));
            return Task.FromResult<IReadOnlyList<ConflictDecision>?>([ConflictDecision.Skip, ConflictDecision.Replace]);
        };
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal(1, reviews);
        Assert.Equal(2, model.LastReport!.Entries.Count(entry => entry.Status == "Succeeded"));
        Assert.True(File.Exists(first));
        Assert.True(File.Exists(Path.ChangeExtension(first, ".cdg")));
        Assert.Equal("keep", File.ReadAllText(Target(1, "cdg")));
        Assert.False(File.Exists(Target(1, "wav")));
        Assert.False(File.Exists(second));
        Assert.True(File.Exists(Target(2, "cdg")));
        Assert.Empty(Directory.GetDirectories(folder, ".karaoke-job-*"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesktopAppliesOnlyApprovedTracksAndShowsOneRowPerPairOrZip(bool deleteOriginals)
    {
        string sourceFolder = TestMediaFixture.NewFolder();
        string source = WriteTrack(sourceFolder, "ABC-001", 1);
        string graphics = Path.ChangeExtension(source, ".cdg");
        string archive = Path.Combine(sourceFolder, "ABC-002.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(source, "tracks/ABC-002.wav");
            zip.CreateEntryFromFile(graphics, "tracks/ABC-002.cdg");
        }

        string output = TestMediaFixture.NewFolder();
        var model = new MainViewModel(Path.Combine(TestMediaFixture.NewFolder(), "settings.xml"));
        model.SelectedOperation = model.Operations.Single(operation => operation.IsAudioTempo);
        Assert.False(model.SelectedOperation.IsValidation);
        Assert.Contains(".mp4", model.SelectedOperation.SourceFileExtensions!);
        Assert.Contains(".avi", model.SelectedOperation.SourceFileExtensions!);
        Assert.Contains(".cdg", model.SelectedOperation.SourceFileExtensions!);
        model.AddInputs([source, graphics, archive]);
        Assert.True(model.StartCommand.CanExecute(null));
        model.ConfigureAudioTempoAsync = async preview =>
        {
            Assert.Equal("100", preview.TempoText);
            Assert.Equal("20", preview.ToleranceText);
            Assert.False(preview.AllowCatchUp);
            Assert.False(preview.ShowTimingDetails);
            Assert.Null(preview.OutputFolder);
            Assert.False(preview.DeleteOriginals);
            await preview.RefreshAsync(TestContext.Current.CancellationToken);
            Assert.Equal(2, preview.Rows.Count);
            Assert.Empty(preview.Issues);
            Assert.False(preview.HasIssues);
            Assert.False(preview.CanApply);
            Assert.Equal(StatusKind.Info, preview.StatusSeverity);
            Assert.Equal("Choose a tempo above or below 100%.", preview.Status);
            Assert.All(preview.Rows, row => Assert.Equal("100%", row.Current));

            preview.TempoText = 112.5m.ToString(CultureInfo.CurrentCulture);
            Assert.Null(preview.BuildPlan());
            await preview.PendingPreview;
            Assert.True(preview.CanApply);
            Assert.Contains(Path.Combine(sourceFolder, "ABC-001 (Tempo 112.5%).wav"),
                Assert.Single(preview.Rows, row => row.Row.Source == source).Details);
            preview.DeleteOriginals = deleteOriginals;
            preview.OutputFolder = output;
            Assert.Equal(deleteOriginals, preview.DeleteOriginals);
            await preview.PendingPreview;
            var loose = Assert.Single(preview.Rows, row => row.Row.Source == source);
            Assert.Equal($"{112.5m:0.#}%", loose.Target);
            Assert.NotNull(loose.Row.MaximumSupportedTempoPercent);
            Assert.Contains(Path.Combine(output, "ABC-001 (Tempo 112.5%).wav"), loose.Details);
            Assert.Contains(Path.Combine(output, "ABC-001 (Tempo 112.5%).cdg"), loose.Details);
            var zipped = Assert.Single(preview.Rows, row => row.Row.Source == archive);
            Assert.Contains(Path.Combine(output, "ABC-002 (Tempo 112.5%).zip"), zipped.Details);
            zipped.Approval!.Included = false;
            var pending = preview.PendingPreview;
            preview.ShowTimingDetails = true;
            Assert.Same(pending, preview.PendingPreview);
            Assert.True(loose.Approval!.Included);
            Assert.False(zipped.Approval.Included);
            return preview.BuildPlan();
        };

        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal("Tempo Report", model.LastReport!.ReportType);
        var result = Assert.Single(model.LastReport.Entries);
        Assert.True(result.Status == "Succeeded", result.Message);
        Assert.Equal(2, result.Outputs.Count);
        Assert.True(File.Exists(Path.Combine(output, "ABC-001 (Tempo 112.5%).wav")));
        Assert.True(File.Exists(Path.Combine(output, "ABC-001 (Tempo 112.5%).cdg")));
        Assert.False(File.Exists(Path.Combine(output, "ABC-002 (Tempo 112.5%).zip")));
        Assert.Equal(!deleteOriginals, File.Exists(source));
        Assert.Equal(!deleteOriginals, File.Exists(graphics));
        Assert.True(File.Exists(archive));
    }

    [Fact]
    public async Task MixedFolderResumesApprovedVideoAndCatchUpPairInOnePlan()
    {
        string folder = TestMediaFixture.NewFolder();
        string audio = WriteTrack(folder, "ABC-001", 120);
        string video = Path.Combine(folder, "ABC-002.mp4");
        File.Copy(await Video.VideoTempoTests.MakeVideoAsync(".mp4"), video);
        string output = TestMediaFixture.NewFolder();
        var preview = new AudioTempoViewModel([folder], false, output)
        {
            TempoText = "120", AllowCatchUp = true, DeleteOriginals = true
        };
        await preview.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.True(preview.HasAudioGraphics);
        Assert.Empty(preview.Issues);
        var pair = Assert.Single(preview.Rows, row => row.Format == "WAV");
        var movie = Assert.Single(preview.Rows, row => row.Format == "MP4");
        Assert.True(movie.Approval!.Included);
        Assert.Equal("—", movie.Maximum);
        Assert.True(pair.Row.UsedCatchUp);
        Assert.False(pair.Approval!.Included);
        Assert.Equal(video, Assert.Single(preview.BuildPlan()!.Rows).Source);
        pair.Approval.Included = true;
        var plan = Assert.IsType<AudioGainPlan>(preview.BuildPlan());
        var recovery = new RecoveryStore(TestMediaFixture.NewFolder());
        var service = new AudioGainService(recovery);
        var interrupt = new SynchronousProgress<ConversionProgress>(progress =>
        {
            if (progress.ActivitySource == video && progress.ActivityLabel == "Processing")
                throw new IOException("Worker interrupted.");
        });
        await Assert.ThrowsAsync<IOException>(() => service.ApplyAsync(plan, interrupt));
        Assert.False(File.Exists(audio));
        Assert.True(File.Exists(video));
        var job = Assert.Single(recovery.Find());
        Assert.Equal("Change Tempo", job.Action);
        var result = await service.ResumeAsync(job);
        Assert.Equal(2, result.Succeeded);
        Assert.False(File.Exists(video));
        Assert.True(File.Exists(Path.Combine(output, "ABC-001 (Tempo 120%).cdg")));
        Assert.True(File.Exists(Path.Combine(output, "ABC-002 (Tempo 120%).mp4")));
        Assert.Empty(recovery.Find());
    }

    [Fact]
    public async Task CatchUpRequiresNewExplicitApprovalAfterEachPreview()
    {
        string source = WriteTrack(TestMediaFixture.NewFolder(), "ABC-001", 120);
        var preview = new AudioTempoViewModel([source], false, TestMediaFixture.NewFolder()) { TempoText = "120" };
        await preview.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Empty(preview.Rows);
        Assert.True(preview.HasIssues);
        var blocked = Assert.Single(preview.Issues);
        Assert.Equal(AudioGainStatus.Blocked, blocked.Row.Status);
        Assert.InRange(blocked.Row.MaximumSupportedTempoPercent!.Value, 100, 119.9m);
        Assert.NotEqual("—", blocked.Maximum);
        Assert.Null(blocked.Approval);
        Assert.False(preview.CanApply);

        preview.AllowCatchUp = true;
        await preview.PendingPreview;
        Assert.Empty(preview.Issues);
        Assert.False(preview.HasIssues);
        var catchUp = Assert.Single(preview.Rows);
        Assert.True(catchUp.Row.UsedCatchUp);
        Assert.NotNull(catchUp.Row.WorstLateAtMilliseconds);
        Assert.Contains("Maximum late shift at", catchUp.Details);
        Assert.False(catchUp.Approval!.Included);
        Assert.False(preview.Selection.HasChoices);
        Assert.False(preview.CanApply);
        preview.Selection.ToggleAllCommand.Execute(null);
        Assert.False(catchUp.Approval.Included);
        catchUp.Approval.Included = true;
        Assert.True(preview.CanApply);

        preview.MaximumDelayText = "99";
        Assert.Null(preview.BuildPlan());
        catchUp.Approval.Included = false;
        catchUp.Approval.Included = true;
        await preview.PendingPreview;
        Assert.False(Assert.Single(preview.Rows).Approval!.Included);
        Assert.Null(preview.BuildPlan());

        preview.TempoText = "invalid";
        await preview.PendingPreview;
        Assert.Empty(preview.Rows);
        Assert.Empty(preview.Issues);
        Assert.Contains("valid number", preview.Status);
        Assert.False(preview.CanApply);

        preview.TempoText = "120";
        preview.ToleranceText = "40";
        await preview.PendingPreview;
        Assert.Equal(AudioGainStatus.Ready, Assert.Single(preview.Rows).Row.Status);
        Assert.Contains("40 ms", preview.MaximumHelp);
        Assert.True(preview.CanApply);
    }

    [Fact]
    public async Task DesktopRecoversAnApprovedTempoChangeWithoutReopeningThePreview()
    {
        string profile = TestMediaFixture.NewFolder();
        string output = TestMediaFixture.NewFolder();
        string source = WriteTrack(TestMediaFixture.NewFolder(), "ABC-001", 1);
        var recovery = new RecoveryStore(Path.Combine(profile, "Recovery"));
        var service = new AudioGainService(recovery);
        var token = TestContext.Current.CancellationToken;
        var scan = await service.ScanTempoAsync([source], false, token: token);
        var approved = await service.PlanTempoAsync(scan, new() { TempoPercent = 95.5m }, output, OverwritePolicy.Fail, token);
        var interrupt = new SynchronousProgress<ConversionProgress>(progress =>
        {
            if (progress.ActivitySource == source && progress.ActivityLabel == "Processing")
                throw new IOException("Worker interrupted.");
        });
        await Assert.ThrowsAsync<IOException>(() => service.ApplyAsync(approved, interrupt, token));

        var model = new MainViewModel(Path.Combine(profile, "settings.xml"));
        model.ConfirmRecoveryAsync = job =>
        {
            Assert.Equal(OperationId.ChangeAudioTempo, job.OperationId);
            return Task.FromResult(MainViewModel.RecoveryChoice.Resume);
        };
        Assert.True(await model.CheckForRecoveryAsync());
        Assert.True(model.SelectedOperation?.IsAudioTempo);
        Assert.Equal("Tempo Report", model.LastReport!.ReportType);
        Assert.Equal("Succeeded", Assert.Single(model.LastReport.Entries).Status);
        Assert.Empty(recovery.Find());
    }

    [Fact]
    public async Task VideoFallbackOnlyChangesTracksThatExceedCdgLimits()
    {
        string folder = TestMediaFixture.NewFolder();
        string dense = WriteTrack(folder, "ABC-001", 400);
        string loose = WriteTrack(folder, "ABC-002", 1);
        var preview = new AudioTempoViewModel([dense, loose], false, null,
            videoSettings: new() { VideoContainer = Core.Video.VideoContainer.AVI }) { TempoText = "200" };
        await preview.RefreshAsync();
        Assert.False(preview.ExportVideo);
        Assert.Equal(dense, Assert.Single(preview.Issues).Row.Source);
        preview.ExportVideo = true;
        await preview.PendingPreview;
        Assert.Empty(preview.Issues);
        var plan = Assert.IsType<AudioGainPlan>(preview.BuildPlan());
        Assert.EndsWith("ABC-001 (Tempo 200%).avi", Assert.Single(plan.Rows, row => row.ExportVideo).Output);
        Assert.EndsWith("ABC-002 (Tempo 200%).cdg", Assert.Single(plan.Rows, row => !row.ExportVideo).GraphicsOutput);
        preview.ExportVideo = false;
        await preview.PendingPreview;
        Assert.Equal(dense, Assert.Single(preview.Issues).Row.Source);
    }

    private static string WriteTrack(string folder, string name, int commands)
    {
        string source = Path.Combine(folder, name + ".wav");
        AudioBenchmarks.WriteWave(source, 2);
        byte[] graphics = new byte[2 * 300 * 24];
        for (int packet = 90; packet < 90 + commands; packet++)
        {
            graphics[packet * 24] = 9;
            graphics[packet * 24 + 1] = 6;
        }
        File.WriteAllBytes(Path.ChangeExtension(source, ".cdg"), graphics);
        return source;
    }
}
