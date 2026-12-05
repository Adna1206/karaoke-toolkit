using System.IO.Compression;
using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.FileOperations.DiscGrouping;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;
using KaraokeToolkit.Core.Naming;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Tests.FileOperations;

public class DiscGroupingTests
{
    [Theory]
    [InlineData(true, false, false, "Abc0123", "Abc-0123")]
    [InlineData(false, true, false, "Abc-0123", "Abc0123")]
    [InlineData(true, false, true, "ABC0123", "Abc-0123")]
    [InlineData(false, true, true, "Abc-0123", "ABC0123")]
    [InlineData(false, false, true, "Abc-0123", "Abc-0123")]
    [InlineData(true, true, true, "ABC0123", "ABC0123")]
    public async Task FolderAndFilenameNormalizationAreIndependent(bool folders, bool files, bool uppercase, string bucket, string filenameDisc)
    {
        string root = TestMediaFixture.NewFolder();
        string audio = Write(root, "Abc-0123-12 - Artist - Title.mp3");
        string graphics = Write(root, "Abc-0123-12 - Artist - Title.cdg");
        string other = Write(root, "XYZ0123-13 - Artist - Other.bin");
        var request = new DiscGroupingRequest([audio, other], NormalizeFolders: folders, NormalizeFiles: files, UppercaseDisc: uppercase);
        var plan = Plan(request);

        Assert.Equal(Path.Combine(root, bucket, filenameDisc + "-12 - Artist - Title.mp3"),
            Assert.Single(plan.Items, item => item.Source == audio).Destination);
        Assert.Equal(Path.Combine(root, bucket, filenameDisc + "-12 - Artist - Title.cdg"),
            Assert.Single(plan.Items, item => item.Source == graphics).Destination);
        Assert.Equal(Path.Combine(root, "XYZ0123", Path.GetFileName(other)),
            Assert.Single(plan.Items, item => item.Source == other).Destination);
        Assert.False(Directory.Exists(Path.Combine(root, bucket)));

        var result = await Apply(request, plan);

        Assert.Equal(3, result.Succeeded);
        Assert.False(File.Exists(audio));
        Assert.False(File.Exists(graphics));
        Assert.All(result.Files, item => Assert.Equal("payload", File.ReadAllText(Assert.Single(item.Outputs))));
        Assert.All(Plan(request with { Inputs = [root], Recurse = true }).Items, item => Assert.Null(item.Destination));
    }

    [Fact]
    public async Task UppercasesACompanionPairAlreadyInItsDiscFolder()
    {
        string folder = Directory.CreateDirectory(Path.Combine(TestMediaFixture.NewFolder(), "Abc0123")).FullName;
        string audio = Write(folder, "Abc0123-12 - Artist - Title.mp3");
        Write(folder, "Abc0123-12 - Artist - Title.cdg");
        var request = new DiscGroupingRequest([audio], NormalizeFiles: true, UppercaseDisc: true);
        var result = await Apply(request, Plan(request));

        Assert.Equal(2, result.Succeeded);
        Assert.Equal(new[] { "ABC0123-12 - Artist - Title.cdg", "ABC0123-12 - Artist - Title.mp3" },
            Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AmbiguousNamesCanBeResolvedBySelectingTheWholeDiscPattern()
    {
        string source = Write(TestMediaFixture.NewFolder(), "ABC-1234 - Artist - Title.bin");
        var request = new DiscGroupingRequest([source]);
        Assert.Contains("ambiguous", Assert.Single(Plan(request).Items).Issue);
        var resolved = Plan(request with { FilenamePattern = KaraokeFilenamePattern.DiscIdArtistTitle });
        Assert.Equal(Path.Combine(Path.GetDirectoryName(source)!, "ABC1234", Path.GetFileName(source)),
            Assert.Single(resolved.Items).Destination);
    }

    [Fact]
    public async Task SkipsDuplicateTargetsAndCompanionsThatAppearAfterPreview()
    {
        string root = TestMediaFixture.NewFolder();
        string duplicate1 = Write(root, "ABC1234-01 - Artist - Duplicate.bin");
        string duplicate2 = Write(root, "ABC-1234-01 - Artist - Duplicate.bin");
        string audio = Write(root, "ABC-1234-02 - Artist - Loose.mp3");
        string graphics = Write(root, "ABC-1234-02 - Artist - Loose.cdg");
        string other = Write(root, "ABC-1234-03 - Artist - Other.bin");
        var request = new DiscGroupingRequest([root], NormalizeFiles: true);
        var plan = Plan(request);
        Assert.All(plan.Items.Where(item => item.Source == duplicate1 || item.Source == duplicate2), item => Assert.Null(item.Destination));
        string destination = Directory.CreateDirectory(Path.Combine(root, "ABC1234")).FullName;
        string unexpected = Write(destination, "ABC1234-02 - Artist - Loose.wav");

        var result = await Apply(request, plan);

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(4, result.Skipped);
        Assert.All(new[] { duplicate1, duplicate2, audio, graphics, unexpected }, path => Assert.True(File.Exists(path)));
        Assert.False(File.Exists(other));
    }

    [Theory]
    [InlineData(false, "Abc-1234-12 - Artist - Title")]
    [InlineData(true, "ABC1234-12 - Artist - Title")]
    [InlineData(true, "Abc1234-12 - Artist - Title")]
    public async Task ZipNormalizationPreservesPayloadsAndExtras(bool inPlace, string sourceStem)
    {
        string root = TestMediaFixture.NewFolder();
        string bucket = Path.Combine(root, "ABC1234");
        string finalStem = "ABC1234-12 - Artist - Title";
        string sourceFolder = inPlace ? Directory.CreateDirectory(bucket).FullName : root;
        string source = Path.Combine(sourceFolder, sourceStem + ".zip");
        WriteZip(source);
        string ambiguous = Path.Combine(root, "ABC-1234-13 - Artist - Ambiguous.zip");
        WriteZip(ambiguous, "different.cdg");
        var request = new DiscGroupingRequest([source, ambiguous], NormalizeFiles: true, UppercaseDisc: true);
        var plan = Plan(request);
        var zip = Assert.Single(plan.Items, item => item.Source == source);
        Assert.Equal(Path.Combine(bucket, finalStem + ".zip"), zip.Destination);
        Assert.Equal(2, zip.ZipMembers.Count);
        Assert.Contains("share a filename stem", Assert.Single(plan.Items, item => item.Source == ambiguous).Issue);

        var result = await Apply(request, plan);

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(zip.Destination, Assert.Single(Directory.GetFiles(bucket, "*.zip")));
        if (!inPlace) Assert.False(File.Exists(source));
        Assert.True(File.Exists(ambiguous));
        using var output = ZipFile.OpenRead(zip.Destination!);
        Assert.Equal("audio", ReadZip(output, $"karaoke/{finalStem}.mp3"));
        Assert.Equal("graphics", ReadZip(output, $"graphics/{finalStem}.cdg"));
        Assert.Equal("artwork", ReadZip(output, "cover.png"));
    }

    [Theory]
    [InlineData(false, true, "ABC-1234")]
    [InlineData(true, false, "ABC1234")]
    public async Task KeepingZipMembersKeepsTheArchiveBytesUnchanged(bool normalizeFiles, bool renameZipMembers, string discId)
    {
        string root = TestMediaFixture.NewFolder();
        string source = Path.Combine(root, "ABC-1234-12 - Artist - Title.zip");
        WriteZip(source);
        byte[] original = File.ReadAllBytes(source);
        var request = new DiscGroupingRequest([source], NormalizeFiles: normalizeFiles, RenameZipMembers: renameZipMembers);
        var plan = Plan(request);
        var item = Assert.Single(plan.Items);
        Assert.Empty(item.ZipMembers);
        Assert.Equal(Path.Combine(root, "ABC1234", discId + "-12 - Artist - Title.zip"), item.Destination);

        var result = await Apply(request, plan);

        Assert.Equal(1, result.Succeeded);
        Assert.False(File.Exists(source));
        Assert.Equal(original, File.ReadAllBytes(item.Destination!));
    }

    [Fact]
    public async Task RecoversAStagedZipAfterTheOriginalWasBackedUp()
    {
        string root = TestMediaFixture.NewFolder();
        const string bucket = "ABC1234";
        string destination = Directory.CreateDirectory(Path.Combine(root, bucket)).FullName;
        string source = Path.Combine(root, "ABC-1234-01 - Artist - Test.zip");
        WriteZip(source);
        var item = Assert.Single(Plan(new([source], NormalizeFiles: true)).Items);
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        const RecoveryVerificationMode mode = RecoveryVerificationMode.XxHash128;
        var group = WorkflowMoves.ApprovedGroup([new(source, item.Destination, "")], mode, FileCheckTiming.BeforeBatch);
        group.ZipRewrite = new(Guid.NewGuid(), item.ZipMembers.ToArray(), item.ZipSourceMetadata!, mode, ZipAlgorithm.Deflate, ZipCompression.Balanced);
        string workspace = ZipRenamePublication.Workspace(group);
        string backups = Directory.CreateDirectory(Path.Combine(workspace, "backups")).FullName;
        string staged = Path.Combine(workspace, Path.GetFileName(item.Destination!));
        using (var session = new WorkflowSession(store, new WorkflowData
        {
            Kind = RecoveryKind.FileMoves, Roots = [root], OperationId = OperationId.GroupByDiscId, Moves = [group],
            VerificationMode = RecoveryVerificationMode.MetadataOnly, SaveResumableRun = true, SkipUnavailableMoveGroups = true
        }))
        {
            session.BeginMoveGroup(0);
            await ArchiveZipConverter.ConvertAsync(source, staged, new(), TestContext.Current.CancellationToken, repackZip: true,
                renamedMembers: item.ZipMembers.ToDictionary(member => member.Source, member => member.Destination));
            DurableJson.Write(Path.Combine(workspace, "recovery.json"), new TransactionJournal
            {
                Version = 2, DestinationSubfolder = bucket, VerificationMode = mode.ToString(),
                Backups = [new(Path.GetFileName(source), "0", group.Items[0].Hash)],
                Outputs = [new(Path.GetFileName(staged), RecoveryFingerprint.Hash(staged, mode))]
            });
            File.Move(source, Path.Combine(backups, "0"));
        }

        var result = WorkflowMoves.Resume(store, Assert.Single(store.Find()), null, TestContext.Current.CancellationToken);

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(item.Destination, Assert.Single(Directory.GetFiles(destination)));
        Assert.False(Directory.Exists(workspace));
        Assert.Empty(store.Find());
    }

    private static DiscGroupingPlan Plan(DiscGroupingRequest request) =>
        DiscGroupingService.Plan(request, FilenameRenameService.ReadInputs(request.Inputs, TestContext.Current.CancellationToken),
            TestContext.Current.CancellationToken);

    private static Task<ConversionResult> Apply(DiscGroupingRequest request, DiscGroupingPlan plan) =>
        new DiscGroupingService(new RecoveryStore(TestMediaFixture.NewFolder())).ApplyAsync(request, plan,
            RecoveryVerificationMode.MetadataOnly, RecoveryVerificationMode.XxHash128, true, FileCheckTiming.BeforeItem, new(),
            token: TestContext.Current.CancellationToken);

    private static string Write(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, "payload");
        return path;
    }

    private static void WriteZip(string path, string graphics = "old.cdg")
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, value) in new[] { ("karaoke/old.mp3", "audio"), ("graphics/" + graphics, "graphics"), ("cover.png", "artwork") })
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(value);
        }
    }

    private static string ReadZip(ZipArchive zip, string name)
    {
        using var reader = new StreamReader(Assert.IsType<ZipArchiveEntry>(zip.GetEntry(name)).Open());
        return reader.ReadToEnd();
    }
}
