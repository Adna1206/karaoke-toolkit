using System.IO.Compression;
using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.Naming;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;

namespace KaraokeToolkit.Tests.FileOperations;

public class ZipFilenameRenameTests
{
    private const string OldStem = "ABC-01 - Artist - Title";
    private const string NewStem = "Title - Artist";
    private static readonly KeyValuePair<string, string>[] Members =
    [new("audio/song.MP3", "audio payload"), new("graphics/song.cdg", "graphics payload"), new("extras/notes.txt", "notes")];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreviewAndPublicationKeepTheMemberPayloadsAndFolders(bool renameMembers)
    {
        string folder = TestMediaFixture.NewFolder();
        string source = Path.Combine(folder, OldStem + ".zip");
        string target = Path.Combine(folder, NewStem + ".zip");
        WriteZip(source, Members);
        byte[] original = File.ReadAllBytes(source);
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var service = new FilenameRenameService(store);
        var request = Request(source, renameMembers);

        var plan = await service.PlanAsync(request);
        var row = Assert.Single(plan.Items);
        Assert.Equal(target, row.Destination);
        ZipMemberRename[] expected = renameMembers
            ? [new("audio/song.MP3", $"audio/{NewStem}.MP3"), new("graphics/song.cdg", $"graphics/{NewStem}.cdg")] : [];
        Assert.Equal(expected, row.ZipMembers);
        Assert.Equal(original, File.ReadAllBytes(source));

        var result = await service.ApplyAsync(request, plan, RecoveryVerificationMode.MetadataOnly, true);
        Assert.Equal(1, result.Succeeded);
        Assert.False(File.Exists(source));
        if (!renameMembers) Assert.Equal(original, File.ReadAllBytes(target));
        using var zip = ZipFile.OpenRead(target);
        Assert.Equal(Members.Length + 1, zip.Entries.Count);
        Assert.NotNull(zip.GetEntry("empty/"));
        foreach (var entry in Members)
        {
            string name = expected.FirstOrDefault(member => member.Source == entry.Key)?.Destination ?? entry.Key;
            using var reader = new StreamReader(Assert.IsType<ZipArchiveEntry>(zip.GetEntry(name)).Open());
            Assert.Equal(entry.Value, reader.ReadToEnd());
        }
        Assert.Empty(store.Find());
        Assert.Empty(Directory.GetDirectories(folder, ".karaoke-job-*"));
    }

    [Fact]
    public async Task AmbiguousAndChangedZipsStayInPlaceWhileOtherItemsContinue()
    {
        string folder = TestMediaFixture.NewFolder();
        string source = Path.Combine(folder, OldStem + ".zip");
        string ambiguous = Path.Combine(folder, "ABC-02 - Artist - Other.zip");
        string loose = Path.Combine(folder, "ABC-03 - Artist - Loose.mp3");
        WriteZip(source, Members);
        WriteZip(ambiguous, [.. Members, new("other.wma", "second audio file")]);
        File.WriteAllText(loose, "loose audio");
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var service = new FilenameRenameService(store);
        var request = Request(folder);

        var plan = await service.PlanAsync(request);
        Assert.Contains(plan.Items, item => item.Source == ambiguous && item.Destination == null &&
            item.Issue!.Contains("exactly one audio file and one CDG file", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(source, File.GetLastWriteTimeUtc(source).AddMinutes(1));

        var result = await service.ApplyAsync(request, plan, RecoveryVerificationMode.MetadataOnly, true);
        Assert.Equal(1, result.Succeeded);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(1, result.Failed);
        Assert.Contains(result.Files, item => item.Source == source && item.Message!.Contains("changed since preview", StringComparison.Ordinal));
        Assert.True(File.Exists(source));
        Assert.True(File.Exists(ambiguous));
        Assert.False(File.Exists(Path.Combine(folder, NewStem + ".zip")));
        Assert.Equal("loose audio", File.ReadAllText(Path.Combine(folder, "Loose - Artist.mp3")));
        Assert.Empty(store.Find());
    }

    [Fact]
    public async Task ZipCanBeRenamedWhenOnlyTheOuterCasingChanges()
    {
        string folder = TestMediaFixture.NewFolder();
        string source = Path.Combine(folder, "abc-01 - Artist - Title.zip");
        WriteZip(source, Members);
        var service = new FilenameRenameService(new RecoveryStore(TestMediaFixture.NewFolder()));
        var request = Request(source) with { DestinationPattern = KaraokeFilenamePattern.DiscIdTrackArtistTitle };
        var plan = await service.PlanAsync(request);
        Assert.True(plan.CanApply);

        var result = await service.ApplyAsync(request, plan, RecoveryVerificationMode.MetadataOnly, true);

        Assert.Equal(1, result.Succeeded);
        string target = Assert.Single(Directory.GetFiles(folder, "*.zip"));
        Assert.Equal(OldStem + ".zip", Path.GetFileName(target));
        using var zip = ZipFile.OpenRead(target);
        Assert.NotNull(zip.GetEntry($"audio/{OldStem}.MP3"));
    }

    [Fact]
    public async Task CancellationBeforePublicationKeepsTheOriginalZipAndCleansStaging()
    {
        string folder = TestMediaFixture.NewFolder();
        string source = Path.Combine(folder, OldStem + ".zip");
        WriteZip(source, Members);
        byte[] original = File.ReadAllBytes(source);
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var service = new FilenameRenameService(store);
        var request = Request(source);
        var plan = await service.PlanAsync(request);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var progress = new SynchronousProgress<ConversionProgress>(update =>
        {
            if (update.ActivitySource == source) cancellation.Cancel();
        });

        var result = await service.ApplyAsync(request, plan, RecoveryVerificationMode.MetadataOnly, true, progress, cancellation.Token);

        Assert.True(result.Cancelled);
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.False(File.Exists(Path.Combine(folder, NewStem + ".zip")));
        Assert.Empty(Directory.GetDirectories(folder, ".karaoke-job-*"));
        Assert.Empty(store.Find());
    }

    [Theory]
    [InlineData("Publishing", false, true)]
    [InlineData("Committed", false, false)]
    [InlineData("Committed", true, false)]
    public async Task RecoverySettlesTheZipBeforeContinuingTheApprovedBatch(string phase, bool receipt, bool resumeBatch)
    {
        string folder = TestMediaFixture.NewFolder();
        string source = Path.Combine(folder, OldStem + ".zip");
        string target = Path.Combine(folder, NewStem + ".zip");
        string loose = Path.Combine(folder, "ABC-03 - Artist - Loose.mp3");
        string looseTarget = Path.Combine(folder, "Loose - Artist.mp3");
        File.WriteAllText(loose, "loose audio");
        WriteZip(source, Members);
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var plan = await new FilenameRenameService(store).PlanAsync(Request(source));
        var item = Assert.Single(plan.Items);
        var group = WorkflowMoves.ApprovedGroup([new(source, target, "")], RecoveryVerificationMode.XxHash128, FileCheckTiming.BeforeBatch);
        group.ZipRewrite = new(Guid.NewGuid(), item.ZipMembers.ToArray(), item.ZipSourceMetadata!,
            RecoveryVerificationMode.XxHash128, ZipAlgorithm.Deflate, ZipCompression.Balanced);
        var next = WorkflowMoves.ApprovedGroup([new(loose, looseTarget, "")], RecoveryVerificationMode.MetadataOnly, FileCheckTiming.BeforeBatch);
        string workspace = ZipRenamePublication.Workspace(group);
        string backups = Path.Combine(workspace, "backups");
        Directory.CreateDirectory(backups);
        string staged = Path.Combine(workspace, Path.GetFileName(target));
        using (var session = new WorkflowSession(store, new WorkflowData
        {
            Kind = RecoveryKind.FileMoves, Roots = [folder], OperationId = OperationId.RenameByPattern, Moves = [group, next],
            VerificationMode = RecoveryVerificationMode.MetadataOnly, SaveResumableRun = resumeBatch, SkipUnavailableMoveGroups = true
        }))
        {
            session.BeginMoveGroup(0);
            await ArchiveZipConverter.ConvertAsync(source, staged, new(), TestContext.Current.CancellationToken, repackZip: true,
                renamedMembers: item.ZipMembers.ToDictionary(member => member.Source, member => member.Destination));
            DurableJson.Write(Path.Combine(workspace, "recovery.json"), new TransactionJournal
            {
                VerificationMode = nameof(RecoveryVerificationMode.XxHash128), Phase = phase,
                Backups = [new(Path.GetFileName(source), "0", RecoveryFingerprint.Hash(source, RecoveryVerificationMode.XxHash128))],
                Outputs = [new(Path.GetFileName(target), RecoveryFingerprint.Hash(staged, RecoveryVerificationMode.XxHash128))]
            });
            File.Move(source, Path.Combine(backups, "0"));
            if (phase == "Committed") File.Move(staged, target);
            if (receipt) session.CompleteMoveGroup(0, [new(source, ConversionStatus.Succeeded, [target], "Published.")]);
        }

        var result = WorkflowMoves.Resume(store, Assert.Single(store.Find()), null, TestContext.Current.CancellationToken);

        Assert.Equal(resumeBatch ? 2 : 1, result.Succeeded);
        Assert.False(File.Exists(source));
        Assert.Equal(resumeBatch, File.Exists(looseTarget));
        Assert.False(Directory.Exists(workspace));
        Assert.Empty(store.Find());
        using var zip = ZipFile.OpenRead(target);
        Assert.NotNull(zip.GetEntry($"graphics/{NewStem}.cdg"));
    }

    private static FilenameRenameRequest Request(string input, bool renameMembers = true) =>
        new([input], KaraokeFilenamePattern.DiscIdTrackArtistTitle, "%TITLE% - %ARTIST%", RenameZipMembers: renameMembers);

    private static void WriteZip(string path, IEnumerable<KeyValuePair<string, string>> members)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        zip.CreateEntry("empty/");
        foreach (var (name, contents) in members)
        {
            using var body = new StreamWriter(zip.CreateEntry(name).Open());
            body.Write(contents);
        }
    }
}
