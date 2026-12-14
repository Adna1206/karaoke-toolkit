using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Tests.Support;
using KaraokeToolkit.Core.FileOperations.TrackGrouping;

namespace KaraokeToolkit.Tests.FileOperations;

public class TrackGroupingExecutionTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task RecursiveGroupingCleansOnlyFoldersEmptiedByMoves(bool move, bool multipleRoots)
    {
        string root = TestMediaFixture.NewFolder();
        string selected = Directory.CreateDirectory(Path.Combine(root, "A")).FullName;
        string old = Path.Combine(selected, "Old");
        string nested = Directory.CreateDirectory(Path.Combine(old, "Nested")).FullName;
        string unrelated = Directory.CreateDirectory(Path.Combine(selected, "Empty")).FullName;
        string retained = Directory.CreateDirectory(Path.Combine(selected, "Retained")).FullName;
        File.WriteAllText(Path.Combine(nested, "ABC-12345.zip"), "first");
        File.WriteAllText(Path.Combine(retained, "ABC-12346.zip"), "second");
        var request = new OperationRequest(OperationId.GroupByTrackId, multipleRoots ? [root, selected] : [selected])
        {
            OutputFolder = multipleRoots ? "" : selected,
            Grouping = new() { Move = move, Recurse = true, UseSelectedFolderRoots = multipleRoots }
        };
        var plan = TrackGroupingPlanner.Plan(request.Inputs, request.OutputFolder, request.Grouping);
        Assert.Equal(2, plan.Items.Count);
        string extra = Path.Combine(retained, "notes.txt");
        File.WriteAllText(extra, "keep");

        var result = await new OperationExecutionService(new RecoveryStore(Path.Combine(root, "index")))
            .ExecuteGroupingAsync(request, plan);

        Assert.False(result.HasIssues);
        Assert.All(plan.Items, item => Assert.True(File.Exists(item.Destination)));
        Assert.Equal(!move, Directory.Exists(old));
        Assert.True(Directory.Exists(unrelated));
        Assert.Equal("keep", File.ReadAllText(extra));
    }

    [Fact]
    public async Task ResumesPreparedCopyFromItsSelectedDestinationRoot()
    {
        string root = TestMediaFixture.NewFolder();
        string first = Directory.CreateDirectory(Path.Combine(root, "First")).FullName;
        string second = Directory.CreateDirectory(Path.Combine(root, "Second")).FullName;
        string group = Directory.CreateDirectory(Path.Combine(second, "ABC-123xx")).FullName;
        string audio = Path.Combine(second, "ABC-12345.mp3");
        string graphics = Path.Combine(second, "ABC-12345.cdg");
        string audioTarget = Path.Combine(group, Path.GetFileName(audio));
        string graphicsTarget = Path.Combine(group, Path.GetFileName(graphics));
        File.WriteAllText(audio, "audio");
        File.WriteAllText(graphics, "graphics");
        var store = new RecoveryStore(Path.Combine(root, "index"));
        var items = new[] { WorkflowMoves.Move(audio, audioTarget), WorkflowMoves.Move(graphics, graphicsTarget) };
        string stagingWorkspace;
        using (var session = new WorkflowSession(store, new WorkflowData
        {
            Kind = RecoveryKind.TrackGrouping, OperationId = OperationId.GroupByTrackId, Roots = [first, second],
            TrackGroupingRoots = [first, second], CopyGrouping = true, Moves = [new() { Items = items }]
        }))
        {
            stagingWorkspace = Path.Combine(second, Path.GetFileName(Path.GetDirectoryName(session.Journal)!));
            string staging = Directory.CreateDirectory(Path.Combine(stagingWorkspace, "copy-0")).FullName;
            session.BeginMoveGroup(0);
            File.Copy(graphics, Path.Combine(staging, "1"));
            session.PrepareCopyGroup(0, items);
            File.Copy(audio, audioTarget);
        }

        var job = Assert.Single(store.Find(second, true));
        Assert.Null(job.Problem);
        var result = await new OperationExecutionService(store).ResumeAsync(job.JournalPath);

        Assert.False(result.HasIssues);
        Assert.Equal("audio", File.ReadAllText(audioTarget));
        Assert.Equal("graphics", File.ReadAllText(graphicsTarget));
        Assert.True(File.Exists(audio));
        Assert.True(File.Exists(graphics));
        Assert.False(Directory.Exists(stagingWorkspace));
        Assert.Empty(store.Find());
    }

    [Theory]
    [InlineData(false, FileCheckTiming.BeforeItem)]
    [InlineData(true, FileCheckTiming.BeforeItem)]
    [InlineData(false, FileCheckTiming.BeforeBatch)]
    [InlineData(true, FileCheckTiming.BeforeBatch)]
    public async Task ApprovedGroupingSkipsBlockedGroupsAndIgnoresNewFiles(bool move, FileCheckTiming timing)
    {
        string root = TestMediaFixture.NewFolder();
        string output = Path.Combine(root, "output");
        string audio = Write("ABC-12345.mp3");
        string graphics = Write("ABC-12345.cdg");
        string blocked = Write("ABC-12346.zip");
        string blockedParent = Write("ABC-12400.zip");
        string ready = Write("ABC-12347.zip");
        var request = new OperationRequest(OperationId.GroupByTrackId, [root])
        {
            OutputFolder = output, Grouping = new() { Move = move }, CheckTiming = timing
        };
        var plan = TrackGroupingPlanner.Plan(request.Inputs, output, request.Grouping);
        string Target(string source) => plan.Items.Single(item => item.Source == source).Destination;
        Directory.CreateDirectory(Path.GetDirectoryName(Target(blocked))!);
        File.WriteAllText(Target(blocked), "occupied");
        File.WriteAllText(Path.GetDirectoryName(Target(blockedParent))!, "file occupies destination folder");
        File.Delete(graphics);
        string added = Write("ABC-12348.zip");
        var recovery = new RecoveryStore(Path.Combine(root, "index"));

        var result = await new OperationExecutionService(recovery).ExecuteGroupingAsync(request, plan);

        Assert.Equal(4, result.Report.Entries.Count(entry => entry.Status == "Skipped"));
        Assert.Equal(ready, Assert.Single(result.Report.Entries, entry => entry.Status == "Succeeded").Source);
        Assert.True(File.Exists(added));
        Assert.True(File.Exists(audio));
        Assert.True(File.Exists(blocked));
        Assert.True(File.Exists(blockedParent));
        Assert.Equal("file occupies destination folder", File.ReadAllText(Path.GetDirectoryName(Target(blockedParent))!));
        Assert.False(File.Exists(Target(audio)));
        Assert.Equal("occupied", File.ReadAllText(Target(blocked)));
        Assert.True(File.Exists(Target(ready)));
        Assert.Empty(recovery.Find());

        string Write(string name)
        {
            string path = Path.Combine(root, name);
            File.WriteAllText(path, name);
            return path;
        }
    }

    [Theory]
    [InlineData(FileCheckTiming.BeforeItem)]
    [InlineData(FileCheckTiming.BeforeBatch)]
    public async Task ApprovedGroupingRetainsRecoveryWhenAPairIsPartiallyMoved(FileCheckTiming timing)
    {
        string root = TestMediaFixture.NewFolder();
        string output = Path.Combine(root, "output");
        string old = Directory.CreateDirectory(Path.Combine(root, "Old")).FullName;
        string graphics = Path.Combine(old, "ABC-12345.cdg");
        string audio = Path.Combine(old, "ABC-12345.mp3");
        File.WriteAllText(graphics, "graphics");
        File.WriteAllText(audio, "audio");
        var request = new OperationRequest(OperationId.GroupByTrackId, [root])
        {
            OutputFolder = output, Grouping = new() { Move = true, Recurse = true }, CheckTiming = timing
        };
        var plan = TrackGroupingPlanner.Plan(request.Inputs, output, request.Grouping);
        string target = plan.Items.Single(item => item.Source == audio).Destination;
        var progress = new SynchronousProgress<ConversionProgress>(update =>
        {
            if (update.ActivitySource == audio)
                File.WriteAllText(target, "late collision");
        });
        var recovery = new RecoveryStore(Path.Combine(root, "index"));
        var service = new OperationExecutionService(recovery);

        await Assert.ThrowsAsync<IOException>(() => service.ExecuteGroupingAsync(request, plan, progress));

        Assert.False(File.Exists(graphics));
        Assert.Equal("audio", File.ReadAllText(audio));
        var job = Assert.Single(recovery.Find());
        Assert.Null(job.Problem);
        var checkpoint = WorkflowSession.Read(job.JournalPath);
        Assert.Equal(MoveCheckpointLog.WorkflowVersion, checkpoint.Version);
        Assert.Equal(RecoveryVerificationMode.MetadataOnly, checkpoint.VerificationMode);
        Assert.Equal(0, checkpoint.ActiveMoveGroup);
        string log = Path.Combine(Path.GetDirectoryName(job.JournalPath)!, "moves.jsonl");
        long committedLength = new FileInfo(log).Length;
        File.AppendAllText(log, "torn record without a newline");
        Assert.Equal(0, WorkflowSession.Read(job.JournalPath).ActiveMoveGroup);
        await Assert.ThrowsAsync<IOException>(() => service.ResumeAsync(job.JournalPath));
        Assert.Equal(committedLength, new FileInfo(log).Length);
        Assert.Equal("late collision", File.ReadAllText(target));
        File.Delete(target);
        var result = await service.ResumeAsync(job.JournalPath);
        Assert.False(result.HasIssues);
        Assert.Equal("audio", File.ReadAllText(target));
        Assert.False(Directory.Exists(old));
        Assert.Empty(recovery.Find());
    }

    [Theory]
    [InlineData(false, FileCheckTiming.BeforeBatch)]
    [InlineData(true, FileCheckTiming.BeforeBatch)]
    [InlineData(false, FileCheckTiming.BeforeItem)]
    [InlineData(true, FileCheckTiming.BeforeItem)]
    public async Task OnlyBatchTimingDetectsAnEditWhileAFileIsWaiting(bool move, FileCheckTiming timing)
    {
        string root = TestMediaFixture.NewFolder();
        string output = Path.Combine(root, "output");
        string first = Path.Combine(root, "ABC-12345.zip");
        string waiting = Path.Combine(root, "ABC-12346.zip");
        string destination = Path.Combine(output, "ABC-123xx", Path.GetFileName(waiting));
        File.WriteAllText(first, "first");
        File.WriteAllText(waiting, "before");
        var request = new OperationRequest(OperationId.GroupByTrackId, [first, waiting])
        {
            OutputFolder = output, Grouping = new() { Move = move }, CheckTiming = timing
        };
        var recovery = new RecoveryStore(Path.Combine(root, "index"));
        var service = new OperationExecutionService(recovery);
        var progress = new SynchronousProgress<ConversionProgress>(update =>
        {
            if (update.Completed != 1 || update.ActivityLabel != null || update.IsIndeterminate) return;
            string journal = Path.Combine(Assert.Single(Directory.GetDirectories(output, ".karaoke-job-workflow-*")), "workflow.json");
            var checkpoint = WorkflowSession.Read(journal);
            Assert.Equal(timing, checkpoint.CheckTiming);
            Assert.Equal(ConversionStatus.Succeeded, Assert.Single(checkpoint.Moves![0].Results!).Status);
            Assert.Equal(timing == FileCheckTiming.BeforeItem, checkpoint.Moves[1].Items[0].Hash.Length == 0);
            File.WriteAllText(waiting, "edited");
        });

        if (timing == FileCheckTiming.BeforeBatch)
        {
            await Assert.ThrowsAsync<IOException>(() => service.ExecuteAsync(request, progress));
            Assert.False(File.Exists(destination));
            Assert.Equal("edited", File.ReadAllText(waiting));
        }
        else
        {
            var result = await service.ExecuteAsync(request, progress);
            Assert.False(result.HasIssues);
            Assert.Equal("edited", File.ReadAllText(destination));
            Assert.Empty(recovery.Find());
        }
    }

    [Theory]
    [InlineData(RecoveryVerificationMode.MetadataOnly, true)]
    [InlineData(RecoveryVerificationMode.None, false)]
    public async Task InterruptedRunRequiringManualReviewCannotResume(RecoveryVerificationMode mode, bool copyGrouping)
    {
        string root = TestMediaFixture.NewFolder();
        string output = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
        string source = Path.Combine(root, "ABC-12345.zip");
        string destination = Path.Combine(output, "track.zip");
        File.WriteAllText(source, "track");
        var store = new RecoveryStore(Path.Combine(root, "index"));
        string journal;
        using (var session = new WorkflowSession(store, new WorkflowData
        {
            Kind = RecoveryKind.TrackGrouping,
            OperationId = OperationId.GroupByTrackId,
            VerificationMode = mode,
            CopyGrouping = copyGrouping,
            Roots = [output, root],
            Moves = [new() { Items = [WorkflowMoves.Move(source, destination, mode)] }]
        }))
            journal = session.Journal;

        Assert.Contains("manual review", Assert.Single(store.Find()).Problem);
        await Assert.ThrowsAsync<IOException>(() => new OperationExecutionService(store).ResumeAsync(journal));
        Assert.True(File.Exists(journal));
        Assert.True(File.Exists(source));
        Assert.False(File.Exists(destination));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OlderGroupingJournalIsReportedButCannotBeResumed(bool copyGrouping)
    {
        string root = TestMediaFixture.NewFolder();
        string output = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
        string source = Path.Combine(root, "ABC-12345.zip");
        string target = Path.Combine(output, Path.GetFileName(source));
        File.WriteAllText(source, "track");
        var store = new RecoveryStore(Path.Combine(root, "index"));
        string journal;
        using (var session = new WorkflowSession(store, new WorkflowData
        {
            Kind = RecoveryKind.TrackGrouping, OperationId = OperationId.GroupByTrackId, CopyGrouping = copyGrouping,
            Roots = [output, root], Moves = [new() { Items = [WorkflowMoves.Move(source, target)] }]
        }))
        {
            journal = session.Journal;
            DurableJson.Write(journal, session.Data with { Version = 2 });
        }

        Assert.Contains("unsupported journal format", Assert.Single(store.Find()).Problem);
        await Assert.ThrowsAsync<IOException>(() => new OperationExecutionService(store).ResumeAsync(journal));
        Assert.True(File.Exists(journal));
        Assert.True(File.Exists(source));
        Assert.False(File.Exists(target));
    }

    [Theory]
    [InlineData(FileCheckTiming.BeforeBatch)]
    [InlineData(FileCheckTiming.BeforeItem)]
    public async Task RecoveryRecreatesUnpublishedCopyStaging(FileCheckTiming timing)
    {
        string root = TestMediaFixture.NewFolder();
        string output = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
        string source = Path.Combine(root, "ABC-12345.zip");
        string target = Path.Combine(output, "ABC-123xx", Path.GetFileName(source));
        File.WriteAllText(source, "complete source");
        var store = new RecoveryStore(Path.Combine(root, "index"));
        string journal;
        using (var session = new WorkflowSession(store, new WorkflowData
        {
            Kind = RecoveryKind.TrackGrouping, OperationId = OperationId.GroupByTrackId, Roots = [output, root],
            CopyGrouping = true, SaveResumableRun = false, CheckTiming = timing,
            Moves = [new() { Items = [WorkflowMoves.Move(source, target, timing: timing)] }]
        }))
        {
            journal = session.Journal;
            session.BeginMoveGroup(0);
            string staging = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(journal)!, "copy-0")).FullName;
            File.WriteAllText(Path.Combine(staging, "0"), "partial");
        }

        File.AppendAllText(Path.Combine(Path.GetDirectoryName(journal)!, "moves.jsonl"), "torn preparation record");
        var checkpoint = WorkflowSession.Read(journal);
        Assert.Equal(0, checkpoint.ActiveMoveGroup);
        Assert.False(checkpoint.Moves![0].CopyPrepared);
        var result = await new OperationExecutionService(store).ResumeAsync(journal);
        Assert.False(result.HasIssues);
        Assert.Equal("complete source", File.ReadAllText(target));
        Assert.Equal("complete source", File.ReadAllText(source));
        Assert.Empty(store.Find());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MoveCanGroupAnExplicitFileWithinTheDestinationRoot(bool continueBatch)
    {
        string root = TestMediaFixture.NewFolder();
        string output = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
        string source = Path.Combine(output, "BKD-33601.zip");
        File.WriteAllText(source, "track");
        var request = new OperationRequest(OperationId.GroupByTrackId, [source])
        {
            OutputFolder = output,
            SaveResumableRun = continueBatch,
            Grouping = new() { Move = true }
        };
        var service = new OperationExecutionService(new RecoveryStore(Path.Combine(root, "index")));
        var plan = TrackGroupingPlanner.Plan(request.Inputs, output, request.Grouping);
        var events = new List<ConversionProgress>();

        var progress = new SynchronousProgress<ConversionProgress>(update =>
        {
            events.Add(update);
            if (update.ActivityLabel == "Processing")
            {
                string workspace = Assert.Single(Directory.GetDirectories(output, ".karaoke-job-workflow-*"));
                var checkpoint = WorkflowSession.Read(Path.Combine(workspace, "workflow.json"));
                Assert.Equal(RecoveryVerificationMode.MetadataOnly, checkpoint.VerificationMode);
                Assert.Equal(FileCheckTiming.BeforeItem, checkpoint.CheckTiming);
                Assert.Equal(0, checkpoint.ActiveMoveGroup);
            }
        });
        var result = await service.ExecuteGroupingAsync(request, plan, progress);

        Assert.False(result.HasIssues);
        Assert.StartsWith("Preparing recovery", events[0].Message);
        Assert.True(events[0].IsIndeterminate);
        Assert.DoesNotContain(events.Skip(1), progress => progress.IsIndeterminate);
        Assert.Equal(100, events[^1].TotalPercent);
        Assert.False(File.Exists(source));
        Assert.Equal("track", File.ReadAllText(Path.Combine(output, "BKD-336xx", "BKD-33601.zip")));
    }

    [Theory]
    [InlineData(false, RecoveryVerificationMode.Sha256, FileCheckTiming.BeforeBatch)]
    [InlineData(false, RecoveryVerificationMode.XxHash128, FileCheckTiming.BeforeBatch)]
    [InlineData(false, RecoveryVerificationMode.MetadataOnly, FileCheckTiming.BeforeBatch)]
    [InlineData(false, RecoveryVerificationMode.None, FileCheckTiming.BeforeBatch)]
    [InlineData(true, RecoveryVerificationMode.Sha256, FileCheckTiming.BeforeBatch)]
    [InlineData(true, RecoveryVerificationMode.XxHash128, FileCheckTiming.BeforeBatch)]
    [InlineData(true, RecoveryVerificationMode.MetadataOnly, FileCheckTiming.BeforeBatch)]
    [InlineData(true, RecoveryVerificationMode.None, FileCheckTiming.BeforeBatch)]
    [InlineData(false, RecoveryVerificationMode.Sha256, FileCheckTiming.BeforeItem)]
    [InlineData(false, RecoveryVerificationMode.XxHash128, FileCheckTiming.BeforeItem)]
    [InlineData(false, RecoveryVerificationMode.MetadataOnly, FileCheckTiming.BeforeItem)]
    [InlineData(false, RecoveryVerificationMode.None, FileCheckTiming.BeforeItem)]
    [InlineData(true, RecoveryVerificationMode.Sha256, FileCheckTiming.BeforeItem)]
    [InlineData(true, RecoveryVerificationMode.XxHash128, FileCheckTiming.BeforeItem)]
    [InlineData(true, RecoveryVerificationMode.MetadataOnly, FileCheckTiming.BeforeItem)]
    [InlineData(true, RecoveryVerificationMode.None, FileCheckTiming.BeforeItem)]
    public async Task WholeFolderPublicationPreservesContentsAndReportsSuccess(bool move, RecoveryVerificationMode verificationMode, FileCheckTiming timing)
    {
        string root = TestMediaFixture.NewFolder();
        string source = Directory.CreateDirectory(Path.Combine(root, "BKD-31xxx")).FullName;
        string nested = Directory.CreateDirectory(Path.Combine(source, "extras")).FullName;
        File.WriteAllText(Path.Combine(nested, "notes.txt"), "contents");
        string output = Path.Combine(root, "output");
        var store = new RecoveryStore(Path.Combine(root, "index"));
        var request = new OperationRequest(OperationId.GroupByTrackId, [source])
        {
            OutputFolder = output,
            RecoveryVerification = verificationMode,
            CheckTiming = timing,
            Grouping = new() { WholeFolders = true, TrailingDigits = 4, Move = move }
        };

        var report = await new OperationExecutionService(store).ExecuteAsync(request);

        Assert.False(report.HasIssues);
        Assert.Equal("contents", File.ReadAllText(Path.Combine(output, "BKD-3xxxx", "BKD-31xxx", "extras", "notes.txt")));
        Assert.Equal(!move, Directory.Exists(source));
        Assert.Empty(store.Find());
    }

    [Theory]
    [InlineData(false, false, FileCheckTiming.BeforeBatch)]
    [InlineData(false, false, FileCheckTiming.BeforeItem)]
    [InlineData(false, true, FileCheckTiming.BeforeBatch)]
    [InlineData(false, true, FileCheckTiming.BeforeItem)]
    [InlineData(true, false, FileCheckTiming.BeforeBatch)]
    [InlineData(true, false, FileCheckTiming.BeforeItem)]
    [InlineData(true, true, FileCheckTiming.BeforeBatch)]
    [InlineData(true, true, FileCheckTiming.BeforeItem)]
    public async Task RecoveryFinishesAPartiallyPublishedPair(bool move, bool continueBatch, FileCheckTiming timing)
    {
        string root = TestMediaFixture.NewFolder();
        string output = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
        string destination = Directory.CreateDirectory(Path.Combine(output, "ABC-123xx")).FullName;
        string audio = Path.Combine(root, "ABC-12345.mp3"), graphics = Path.ChangeExtension(audio, ".cdg");
        File.WriteAllText(audio, "audio");
        File.WriteAllText(graphics, "graphics");
        string audioTarget = Path.Combine(destination, Path.GetFileName(audio));
        string graphicsTarget = Path.Combine(destination, Path.GetFileName(graphics));
        string waiting = Path.Combine(root, "ABC-12346.zip");
        string waitingTarget = Path.Combine(destination, Path.GetFileName(waiting));
        File.WriteAllText(waiting, "waiting");
        var store = new RecoveryStore(Path.Combine(root, "index"));
        string journal;
        using (var session = new WorkflowSession(store, new WorkflowData
        {
            Kind = RecoveryKind.TrackGrouping,
            OperationId = OperationId.GroupByTrackId,
            Roots = [output, root],
            SaveResumableRun = continueBatch,
            CheckTiming = timing,
            CopyGrouping = !move,
            Moves = [
                new() { Items = [WorkflowMoves.Move(audio, audioTarget, timing: move ? FileCheckTiming.BeforeBatch : timing),
                    WorkflowMoves.Move(graphics, graphicsTarget, timing: move ? FileCheckTiming.BeforeBatch : timing)] },
                new() { Items = [WorkflowMoves.Move(waiting, waitingTarget, timing: timing)] }
            ]
        }))
        {
            journal = session.Journal;
            session.BeginMoveGroup(0);
            if (move) File.Move(audio, audioTarget);
            else
            {
                string staging = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(journal)!, "copy-0")).FullName;
                var items = session.Data.Moves![0].Items.Select((item, index) =>
                {
                    string staged = Path.Combine(staging, index.ToString());
                    File.Copy(item.Source, staged);
                    return item with { Hash = RecoveryFingerprint.Hash(staged) };
                }).ToArray();
                session.PrepareCopyGroup(0, items);
                File.Move(Path.Combine(staging, "0"), audioTarget);
            }
        }

        var job = Assert.Single(store.Find());
        Assert.Equal(!move, WorkflowSession.Read(journal).Moves![0].CopyPrepared);
        Assert.Equal(RecoveryKind.TrackGrouping, job.Kind);
        Assert.Equal(continueBatch, job.ContinueBatchAfterRecovery);
        var result = await new OperationExecutionService(store).ResumeAsync(journal);

        Assert.False(result.HasIssues);
        Assert.Equal("audio", File.ReadAllText(audioTarget));
        Assert.Equal("graphics", File.ReadAllText(graphicsTarget));
        Assert.Equal(!move, File.Exists(graphics));
        Assert.Equal(continueBatch, File.Exists(waitingTarget));
        Assert.Equal(!move || !continueBatch, File.Exists(waiting));
        Assert.Empty(store.Find());
    }
}
