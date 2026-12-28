using KaraokeToolkit.Core.Audio.Adjustment;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;
using KaraokeToolkit.Core.FileOperations.TrackGrouping;
using KaraokeToolkit.Core.Recipes;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Tagging;
using KaraokeToolkit.Core.Validation;

namespace KaraokeToolkit.Tests.Execution;

public class OperationPauseTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task ARequestOnlyStopsItsOwnWorkerAndCancellationWakesIt()
    {
        using var cancellation = new CancellationTokenSource();
        using var unrelated = new CancellationTokenSource();
        using var pause = new OperationPause(cancellation.Token);
        var request = pause.RequestAsync();
        await Task.Run(() => OperationPause.WaitAsync(unrelated.Token)).WaitAsync(Timeout);
        Assert.False(request.IsCompleted);
        var worker = Task.Run(() => OperationPause.WaitAsync(cancellation.Token));
        Assert.True(await request.WaitAsync(Timeout));
        Assert.False(worker.IsCompleted);
        cancellation.Cancel();
        await worker.WaitAsync(Timeout);
        Assert.False(await pause.RequestAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConversionStopsBetweenVerifiedOutputsAndCleansUpOnCancelOrResume(bool cancel)
    {
        string folder = TwoTracks();
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var request = new ConversionRetry(OperationId.AudioGToZip, [folder],
            new() { DeleteOldFiles = false, AutoCreateCueText = false }, OverwritePolicy.Fail);
        var result = await PauseDuringAsync((progress, token) =>
            new SelectionConversionService(store).RunAsync(request, progress, token),
            p => p.ActivityLabel == "Processing", () =>
            {
                Assert.True(File.Exists(Path.Combine(folder, "ABC-12345.zip")));
                Assert.False(File.Exists(Path.Combine(folder, "ABC-12346.zip")));
            }, cancel);

        Assert.Equal(cancel, result.Cancelled);
        Assert.Equal(cancel ? 1 : 2, result.Succeeded);
        Assert.Equal(result.Succeeded, Directory.GetFiles(folder, "*.zip").Length);
        Assert.Empty(Directory.GetDirectories(folder, ".karaoke-job-*"));
        Assert.Empty(store.Find());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SecondWindowCannotRecoverAQueuedFolderWhileTheFirstIsPaused(bool cancel)
    {
        string[] folders = [TwoTracks(), TwoTracks()];
        Array.Sort(folders, InputSelection.Paths);
        string index = TestMediaFixture.NewFolder();
        var request = new ConversionRetry(OperationId.AudioGToZip, folders,
            new() { DeleteOldFiles = false, AutoCreateCueText = false }, OverwritePolicy.Fail);
        var other = new RecoveryStore(index);
        var result = await PauseDuringAsync((progress, token) =>
            new SelectionConversionService(new(index)).RunAsync(request, progress, token),
            p => p.ActivityLabel == "Processing", () =>
            {
                Assert.Empty(other.Find());
                foreach (string folder in folders)
                {
                    string directory = Assert.Single(Directory.GetDirectories(folder, ".karaoke-job-run-*"));
                    Assert.Empty(other.Find(folder));
                    var stale = new RecoveryJob(Path.Combine(directory, "run.json"), folder, request.Action.ToString(), 0, 2);
                    Assert.ThrowsAny<IOException>(() => other.Abandon(stale));
                    var busy = Assert.Throws<IOException>(() =>
                        new RunSession(other, new(request.Action, folder, request.Options), request.Policy, []));
                    Assert.Contains("running or paused", busy.Message);
                    Assert.Contains(folder, busy.Message);
                }
            }, cancel);

        Assert.Equal(cancel, result.Cancelled);
        Assert.Equal(cancel ? 1 : 4, result.Succeeded);
        Assert.Empty(other.Find());
        Assert.All(folders, folder => Assert.Empty(Directory.GetDirectories(folder, ".karaoke-job-run-*")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PausingBeforeConflictReviewDefersThePromptAndProtectsExistingFiles(bool cancel)
    {
        string folder = TwoTracks();
        string existing = Path.Combine(folder, "ABC-12345.zip");
        File.WriteAllText(existing, "original");
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var request = new ConversionRetry(OperationId.AudioGToZip, [folder],
            new() { DeleteOldFiles = false, AutoCreateCueText = false }, OverwritePolicy.Ask);
        int reviews = 0;
        var result = await PauseDuringAsync((progress, token) =>
            new SelectionConversionService(store).RunAsync(request, progress, token, resolveConflicts: (conflicts, _) =>
            {
                reviews++;
                Assert.Empty(new RecoveryStore(store.IndexDirectory).Find());
                Assert.Single(conflicts);
                return Task.FromResult<IReadOnlyList<ConflictDecision>?>([ConflictDecision.Skip]);
            }), p => p.Message == "Reviewing existing output files…", () =>
            {
                Assert.Equal(0, reviews);
                Assert.Empty(new RecoveryStore(store.IndexDirectory).Find(folder));
                Assert.Equal("original", File.ReadAllText(existing));
                Assert.True(File.Exists(Path.Combine(folder, "ABC-12346.zip")));
            }, cancel);

        Assert.Equal(cancel, result.Cancelled);
        Assert.Equal(cancel ? 0 : 1, reviews);
        Assert.Equal(1, result.Succeeded);
        Assert.Equal("original", File.ReadAllText(existing));
        Assert.Empty(Directory.GetDirectories(folder, ".karaoke-job-*"));
        Assert.Empty(store.Find());
    }

    [Fact]
    public async Task PausedRecipeRecoveryReclaimsItsQueuedConversions()
    {
        string[] folders = [TwoTracks(), TwoTracks()];
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var options = new ConversionOptions { AutoCreateCueText = false, DeleteOldFiles = false };
        var recipe = new RecipeDefinition
        {
            Name = "Across folders",
            Steps = [new() { OperationId = nameof(OperationId.AudioGToZip), Options = options }]
        };
        using (var session = new WorkflowSession(store, new WorkflowData
        {
            Kind = RecoveryKind.Recipe, Roots = folders, Inputs = folders, CurrentInputs = folders, Recipe = recipe
        }))
        {
            session.Enter();
            session.StartStep();
            session.Data.Conversions = folders.Select(folder => new WorkflowConversion
            {
                Folder = folder, Sources = Directory.GetFiles(folder, "*.cdg").Order().ToArray()
            }).ToList();
            foreach (var plan in session.Data.Conversions)
            {
                using var child = new RunSession(store, new(OperationId.AudioGToZip, plan.Folder, options),
                    OverwritePolicy.Fail, plan.Sources);
            }
        }
        var job = Assert.Single(store.Find());
        var result = await PauseDuringAsync((progress, token) =>
            new RecipeRunner(new RecipeStepExecutor(store), store).ResumeAsync(job, progress, token),
            p => p.ActivityLabel?.EndsWith("Processing", StringComparison.Ordinal) == true, () =>
            {
                var other = new RecoveryStore(store.IndexDirectory);
                Assert.Empty(other.Find());
                string queued = Assert.Single(Directory.GetDirectories(folders[1], ".karaoke-job-run-*"));
                // Check the child's own lease, even though discovery normally folds it into the parent.
                Assert.ThrowsAny<IOException>(() => { using var claim = RunSession.Lease(queued); });
            });
        Assert.Empty(result.StopReason);
        Assert.Equal(4, Assert.Single(result.Steps).Result.Succeeded);
        Assert.Empty(store.Find());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GroupingFinishesBothCompanionsBeforePausing(bool move)
    {
        string source = TwoTracks();
        var request = new OperationRequest(OperationId.GroupByTrackId, [source])
        {
            OutputFolder = TestMediaFixture.NewFolder(), Grouping = new() { Move = move }
        };
        var plan = TrackGroupingPlanner.Plan(request.Inputs, request.OutputFolder, request.Grouping);
        Assert.Equal(4, plan.Items.Count);
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var result = await PauseDuringAsync((progress, token) =>
            new OperationExecutionService(store).ExecuteGroupingAsync(request, plan, progress, token),
            p => p.ActivityLabel == "Processing", () =>
            {
                var published = plan.Items.Where(i => File.Exists(i.Destination)).ToArray();
                Assert.Equal(2, published.Length);
                Assert.Single(published.Select(i => Path.GetFileNameWithoutExtension(i.Source)).Distinct());
                Assert.All(published, item => Assert.Equal(!move, File.Exists(item.Source)));
            }, cancel: true);

        Assert.True(result.Report.Cancelled);
        Assert.Equal(2, plan.Items.Count(i => File.Exists(i.Destination)));
        Assert.Empty(store.Find());
    }

    [Fact]
    public async Task RecipeRecoverySettlesAnInterruptedPairBeforeAcknowledgingAnImmediatePause()
    {
        string root = TwoTracks();
        string target = Directory.CreateDirectory(Path.Combine(root, "A")).FullName;
        string audio = Path.Combine(root, "ABC-12345.wav"), cdg = Path.ChangeExtension(audio, ".cdg");
        string next = Path.Combine(root, "ABC-12346.wav"), companion = Path.ChangeExtension(next, ".cdg");
        string Moved(string file) => Path.Combine(target, Path.GetFileName(file));
        var recipe = new RecipeDefinition { Steps = [new() { OperationId = "OrganizeFiles" }] };
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        using (var session = new WorkflowSession(store, new WorkflowData
        {
            Kind = RecoveryKind.Recipe, Roots = [root], Inputs = [root], CurrentInputs = [root], Recipe = recipe
        }))
        {
            session.StartStep();
            session.Data.Moves =
            [
                new() { Items = [WorkflowMoves.Move(audio, Moved(audio)), WorkflowMoves.Move(cdg, Moved(cdg))] },
                new() { Items = [WorkflowMoves.Move(next, Moved(next)), WorkflowMoves.Move(companion, Moved(companion))] }
            ];
            session.Save();
            File.Move(audio, Moved(audio)); // An interruption before the group receipt.
        }

        using var cancellation = new CancellationTokenSource();
        using var pause = new OperationPause(cancellation.Token);
        var paused = pause.RequestAsync();
        var worker = new RecipeRunner(recovery: store).ResumeAsync(Assert.Single(store.Find()), token: cancellation.Token);
        try
        {
            await Task.WhenAny(worker, paused).WaitAsync(Timeout);
            if (worker.IsCompleted) await worker;
            Assert.False(worker.IsCompleted);
            Assert.True(await paused);
            Assert.True(File.Exists(Moved(audio)));
            Assert.True(File.Exists(Moved(cdg)));
            Assert.True(File.Exists(next));
            Assert.True(File.Exists(companion));
        }
        finally { pause.Resume(); }
        var result = await worker.WaitAsync(Timeout);
        Assert.Empty(result.StopReason);
        Assert.True(File.Exists(Moved(next)));
        Assert.True(File.Exists(Moved(companion)));
        Assert.Empty(store.Find());
    }

    [Fact]
    public async Task ValidationStopsBeforeTheNextPairAndRetainsCompletedFindings()
    {
        string folder = TwoTracks();
        var result = await PauseDuringAsync((progress, token) =>
            new ValidationService().ScanAsync([folder], true, progress, token),
            p => p.Completed == 2, () => { }, cancel: true);
        Assert.True(result.Cancelled);
        Assert.Equal(4, result.FoundItems);
        Assert.Equal(2, result.CompletedItems);
        Assert.Single(result.Findings);
    }

    [Fact]
    public async Task PausingBetweenRecipeStepsCanPreventTheNextStepWithoutUndoingTheFirst()
    {
        string folder = TestMediaFixture.NewFolder();
        string original = Path.Combine(folder, "ABC123 - Artist - Title.zip");
        string renamed = Path.Combine(folder, "ABC-123 - Artist - Title.zip");
        File.WriteAllText(original, "payload");
        var step = new RecipeStep { OperationId = nameof(OperationId.ChangeTrackIdSeparator) };
        var recipe = new RecipeDefinition { Steps = [step, step with
        {
            Options = new() { TrackIdSeparator = TrackIdSeparatorMode.Remove }
        }] };
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var result = await PauseDuringAsync((progress, token) =>
            new RecipeRunner(recovery: store).RunAsync(recipe, [folder], progress, token),
            p => p.Message == "Completed step 1/2.", () => Assert.True(File.Exists(renamed)), cancel: true);

        Assert.True(result.Cancelled);
        Assert.Single(result.Steps);
        Assert.Equal("payload", File.ReadAllText(renamed));
        Assert.Empty(store.Find());
    }

    [Fact]
    public async Task TaggingAndAudioProcessingPauseBeforeTheNextFile()
    {
        string folder = TwoTracks();
        string[] tracks = Directory.GetFiles(folder, "*.wav").Order().ToArray();
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var tags = new KaraokeTaggingService(store);
        var files = await tags.PlanAsync(tracks, "%TITLE%", false);
        var tagged = await PauseDuringAsync((progress, token) =>
            tags.ApplyAsync(files, new(), new(), progress, token), p => p.Completed == 1, () =>
            {
                Assert.Equal("ABC-12345", KaraokeTaggingService.ReadTags(tracks[0]).Title);
                Assert.Null(KaraokeTaggingService.ReadTags(tracks[1]).Title);
            });
        Assert.Equal(2, tagged.Succeeded);

        var gain = new AudioGainService(store);
        var scan = await gain.ScanAsync(tracks, false);
        string output = TestMediaFixture.NewFolder();
        var plan = gain.Plan(scan, new() { Mode = AudioGainMode.Offset, OffsetDb = -3 }, output, OverwritePolicy.Fail);
        var adjusted = await PauseDuringAsync((progress, token) =>
            gain.ApplyAsync(plan, progress, token), p => p.ActivityLabel == "Processing",
            () => Assert.Single(Directory.GetFiles(output, "*.wav")));
        Assert.Equal(2, adjusted.Succeeded);
        Assert.Empty(store.Find());
    }

    private static string TwoTracks()
    {
        string folder = TestMediaFixture.NewFolder();
        TestMediaFixture.Seed(folder, OperationId.AudioGToBin, "keep");
        foreach (string extension in new[] { ".wav", ".cdg" })
        {
            string first = Path.Combine(folder, "ABC-12345" + extension);
            File.Move(Path.Combine(folder, "song" + extension), first);
            File.Copy(first, Path.Combine(folder, "ABC-12346" + extension));
        }
        return folder;
    }

    // The progress callback requests the pause inline. Only the worker's acknowledgement
    // allows the test to inspect files, independently of task scheduling or disk speed.
    private static async Task<T> PauseDuringAsync<T>(Func<IProgress<ConversionProgress>, CancellationToken, Task<T>> start,
        Func<ConversionProgress, bool> when, Action inspect, bool cancel = false)
    {
        using var cancellation = new CancellationTokenSource();
        using var pause = new OperationPause(cancellation.Token);
        var requested = new TaskCompletionSource<Task<bool>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = start(new SynchronousProgress<ConversionProgress>(p =>
        {
            if (!requested.Task.IsCompleted && when(p)) requested.SetResult(pause.RequestAsync());
        }), cancellation.Token);
        try
        {
            var paused = requested.Task.Unwrap();
            await Task.WhenAny(paused, worker).WaitAsync(Timeout);
            if (worker.IsCompleted) await worker;
            Assert.False(worker.IsCompleted, "The operation finished without reaching the requested pause.");
            Assert.True(await paused);
            inspect();
        }
        finally
        {
            if (cancel) cancellation.Cancel();
            else pause.Resume();
        }
        return await worker.WaitAsync(Timeout);
    }
}
