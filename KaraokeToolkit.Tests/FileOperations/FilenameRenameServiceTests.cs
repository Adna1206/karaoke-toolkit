using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.Naming;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;

namespace KaraokeToolkit.Tests.FileOperations;

public class FilenameRenameServiceTests
{
    private const string SourcePattern = "%DISC%-%TRACK% %TITLE% - %ARTIST%";
    private const string Before = "Hazz 20-02 I Can't Help But Wonder Where I'm Bound - Tom Paxton";
    private const string After = "HAZZ20-02 - Tom Paxton - I Can't Help But Wonder Where I'm Bound";

    [Theory]
    [InlineData("  abc123-01_some__song ", "ABC123-01 Some Song")]
    [InlineData("artist_name", "Artist Name")]
    [InlineData("abc-123_ABBA_-_hello", "ABC-123 Abba - Hello")]
    public void CleanupOnlyUppercasesRecognizedIds(string before, string after) =>
        Assert.Equal(after, new FilenameCleanupOptions().CleanStem(before));

    [Fact]
    public async Task CleanupRejectsACompanionAddedAfterPreview()
    {
        string folder = TestMediaFixture.NewFolder();
        string source = Write(folder, "one_two.mp3", "audio");
        var service = new FilenameRenameService(new RecoveryStore(TestMediaFixture.NewFolder()));
        var request = new FilenameCleanupOptions().ForInputs([source], false);
        var plan = await service.PlanAsync(request);
        Write(folder, "one_two.cdg", "graphics");
        var result = await service.ApplyAsync(request, plan, RecoveryVerificationMode.MetadataOnly, true);
        Assert.Equal(1, result.Skipped);
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task CleanupChangesOneExtensionAndSkipsCollisions()
    {
        string folder = TestMediaFixture.NewFolder();
        Write(folder, "Song.MP3", "audio");
        Write(folder, "Song.cdg", "graphics");
        Write(folder, "one_two.bin", "1");
        Write(folder, "one__two.bin", "2");
        var service = new FilenameRenameService(new RecoveryStore(TestMediaFixture.NewFolder()));
        var request = new FilenameCleanupOptions().ForInputs([folder], false);
        var plan = await service.PlanAsync(request);
        Assert.Single(plan.Items, row => row.Destination != null);
        var result = await service.ApplyAsync(request, plan, RecoveryVerificationMode.MetadataOnly, true);
        Assert.Equal(1, result.Succeeded);
        Assert.Equal(3, result.Skipped);
        Assert.Contains(Path.Combine(folder, "Song.mp3"), Directory.GetFiles(folder), StringComparer.Ordinal);
        Assert.Equal("graphics", File.ReadAllText(Path.Combine(folder, "Song.cdg")));
        Assert.Equal("1", File.ReadAllText(Path.Combine(folder, "one_two.bin")));
        Assert.Equal("2", File.ReadAllText(Path.Combine(folder, "one__two.bin")));
    }

    [Fact]
    public async Task SelectedAudioPreviewsAndRenamesBothFilesWithoutChangingTheirContents()
    {
        string folder = TestMediaFixture.NewFolder();
        string audio = Write(folder, Before + ".MP3", "audio");
        string graphics = Write(folder, Before + ".cdg", "graphics");
        string unrelated = Write(folder, Before + ".zip", "other");
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var service = new FilenameRenameService(store);
        var request = new FilenameRenameRequest([audio], SourcePattern, KaraokeFilenamePattern.DiscIdTrackArtistTitle);

        var plan = await service.PlanAsync(request);
        Assert.True(plan.CanApply);
        Assert.Equal(new[] { After + ".cdg", After + ".MP3" }.Order(StringComparer.OrdinalIgnoreCase),
            plan.Items.Select(row => Path.GetFileName(row.Destination)).Order(StringComparer.OrdinalIgnoreCase));
        Assert.True(File.Exists(audio));
        Assert.True(File.Exists(graphics));

        var result = await service.ApplyAsync(request, plan, RecoveryVerificationMode.XxHash128, true);
        Assert.Equal(2, result.Succeeded);
        Assert.False(File.Exists(audio));
        Assert.False(File.Exists(graphics));
        Assert.Equal("audio", File.ReadAllText(Path.Combine(folder, After + ".MP3")));
        Assert.Equal("graphics", File.ReadAllText(Path.Combine(folder, After + ".cdg")));
        Assert.Equal("other", File.ReadAllText(unrelated));
        Assert.Empty(store.Find());
    }

    [Fact]
    public async Task UppercaseDiscCanBeTurnedOffIndependentlyOfRemovingWhitespace()
    {
        string folder = TestMediaFixture.NewFolder();
        string audio = Write(folder, Before + ".mp3", "audio");
        var service = new FilenameRenameService();
        var request = new FilenameRenameRequest([audio], SourcePattern, KaraokeFilenamePattern.DiscIdTrackArtistTitle,
            RemoveDiscWhitespace: true);

        Assert.True(request.UppercaseDisc);
        var uppercase = await service.PlanAsync(request);
        Assert.Equal(After + ".mp3", Path.GetFileName(Assert.Single(uppercase.Items).Destination));
        var originalCase = await service.PlanAsync(request with { UppercaseDisc = false });
        Assert.Equal("Hazz20-02 - Tom Paxton - I Can't Help But Wonder Where I'm Bound.mp3",
            Path.GetFileName(Assert.Single(originalCase.Items).Destination));
    }

    [Fact]
    public async Task UppercaseDiscCanPublishACaseOnlyRenameForAnAudioGraphicsPair()
    {
        string folder = TestMediaFixture.NewFolder();
        const string originalStem = "Abc20-02 - Artist - Title";
        const string renamedStem = "ABC20-02 - Artist - Title";
        string audio = Write(folder, originalStem + ".mp3", "audio");
        Write(folder, originalStem + ".cdg", "graphics");
        var service = new FilenameRenameService(new RecoveryStore(TestMediaFixture.NewFolder()));
        var request = new FilenameRenameRequest([audio], KaraokeFilenamePattern.DiscIdTrackArtistTitle,
            KaraokeFilenamePattern.DiscIdTrackArtistTitle);

        var plan = await service.PlanAsync(request);
        Assert.True(plan.CanApply);
        var result = await service.ApplyAsync(request, plan, RecoveryVerificationMode.XxHash128, true);

        Assert.Equal(2, result.Succeeded);
        Assert.Equal(new[] { renamedStem + ".cdg", renamedStem + ".mp3" },
            Directory.GetFiles(folder).Select(Path.GetFileName).Where(name => name != ".karaoke-run-lease").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ChangedPreviewAndAnOccupiedCompanionNameCannotPublish()
    {
        string folder = TestMediaFixture.NewFolder();
        string audio = Write(folder, Before + ".mp3", "audio");
        string graphics = Write(folder, Before + ".cdg", "graphics");
        var service = new FilenameRenameService(new RecoveryStore(TestMediaFixture.NewFolder()));
        var request = new FilenameRenameRequest([graphics], SourcePattern, KaraokeFilenamePattern.DiscIdTrackArtistTitle,
            RemoveDiscWhitespace: true);
        var approved = await service.PlanAsync(request);

        string occupied = Write(folder, After + ".flac", "unrelated audio");
        var current = await service.PlanAsync(request);
        Assert.False(current.CanApply);
        Assert.All(current.Items, item =>
        {
            Assert.Null(item.Destination);
            Assert.Contains("destination name is already in use", item.Issue);
        });
        var result = await service.ApplyAsync(request, approved, RecoveryVerificationMode.Sha256, true);
        Assert.Equal(2, result.Skipped);
        Assert.Equal("audio", File.ReadAllText(audio));
        Assert.Equal("graphics", File.ReadAllText(graphics));
        Assert.Equal("unrelated audio", File.ReadAllText(occupied));
        Assert.False(File.Exists(Path.Combine(folder, After + ".cdg")));
    }

    [Fact]
    public async Task DuplicateDestinationsAreSkippedAndMissingFieldsAreExplained()
    {
        string folder = TestMediaFixture.NewFolder();
        Write(folder, "ABC-01 - Artist - Title.zip", "first");
        Write(folder, "ABC-02 - Artist - Title.zip", "second");
        var service = new FilenameRenameService(new RecoveryStore(TestMediaFixture.NewFolder()));
        var request = new FilenameRenameRequest([folder], KaraokeFilenamePattern.DiscIdTrackArtistTitle, "%TITLE%");

        var duplicate = await service.PlanAsync(request);
        Assert.False(duplicate.CanApply);
        Assert.All(duplicate.Items, item =>
        {
            Assert.Null(item.Destination);
            Assert.Contains("Multiple inputs", item.Issue);
        });

        var missing = await service.PlanAsync(request with
        {
            SourcePattern = KaraokeFilenamePattern.DiscIdArtistTitle,
            DestinationPattern = KaraokeFilenamePattern.DiscIdTrackArtistTitle
        });
        Assert.False(missing.CanApply);
        Assert.All(missing.Items, item => Assert.Contains("does not supply %TRACK%", item.Issue));
    }

    [Fact]
    public async Task AppliesReadyRenamesAndReportsTheReasonForEverySkippedGroupMember()
    {
        string folder = TestMediaFixture.NewFolder();
        string audio = Write(folder, "ABC-01 - Artist - Occupied.mp3", "audio");
        string graphics = Write(folder, "ABC-01 - Artist - Occupied.cdg", "graphics");
        string occupied = Write(folder, "Occupied.mp3", "original destination");
        string first = Write(folder, "ABC-02 - Artist - Duplicate.zip", "first");
        string second = Write(folder, "ABC-03 - Artist - Duplicate.zip", "second");
        string ready = Write(folder, "ABC-04 - Artist - Ready.zip", "ready");
        var service = new FilenameRenameService(new RecoveryStore(TestMediaFixture.NewFolder()));
        var request = new FilenameRenameRequest([audio, first, second, ready], KaraokeFilenamePattern.DiscIdTrackArtistTitle, "%TITLE%");

        var preview = await service.PlanAsync(request);
        Assert.True(preview.CanApply);
        Assert.Equal(ready, Assert.Single(preview.Items, item => item.Destination != null).Source);
        var result = await service.ApplyAsync(request, preview, RecoveryVerificationMode.MetadataOnly, true);

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(4, result.Skipped);
        Assert.Contains(result.Files, item => item.Source == audio && item.Message!.Contains("destination name is already in use"));
        Assert.Contains(result.Files, item => item.Source == graphics && item.Message!.Contains("destination name is already in use"));
        Assert.All(result.Files.Where(item => item.Source == first || item.Source == second),
            item => Assert.Contains("Multiple inputs", item.Message));
        Assert.All(new[] { audio, graphics, first, second }, path => Assert.True(File.Exists(path)));
        Assert.Equal("original destination", File.ReadAllText(occupied));
        Assert.False(File.Exists(Path.Combine(folder, "Occupied.cdg")));
        Assert.False(File.Exists(Path.Combine(folder, "Duplicate.zip")));
        Assert.Equal("ready", File.ReadAllText(Path.Combine(folder, "Ready.zip")));
        Assert.False(File.Exists(ready));
    }

    [Fact]
    public async Task DestinationCompanionAddedDuringPreparationPreventsRename()
    {
        string folder = TestMediaFixture.NewFolder();
        string audio = Write(folder, Before + ".mp3", "audio");
        string graphics = Write(folder, Before + ".cdg", "graphics");
        var service = new FilenameRenameService(new RecoveryStore(TestMediaFixture.NewFolder()));
        var request = new FilenameRenameRequest([audio], SourcePattern, KaraokeFilenamePattern.DiscIdTrackArtistTitle,
            RemoveDiscWhitespace: true);
        var approved = await service.PlanAsync(request);
        var progress = new SynchronousProgress<ConversionProgress>(update =>
        {
            if (update.IsIndeterminate)
                Write(folder, After + ".flac", "unrelated audio");
        });

        var result = await service.ApplyAsync(request, approved, RecoveryVerificationMode.Sha256, true, progress);
        Assert.Equal(2, result.Skipped);
        Assert.True(File.Exists(audio));
        Assert.True(File.Exists(graphics));
        Assert.False(File.Exists(Path.Combine(folder, After + ".cdg")));
    }

    [Theory]
    [InlineData(false, OperationId.RenameByPattern)]
    [InlineData(true, OperationId.RenameByPattern)]
    [InlineData(true, OperationId.CleanUpFilenames)]
    [InlineData(false, OperationId.CleanUpFilenames)]
    public async Task RecoveryCompletesAPreviouslyApprovedPartialPair(bool casingOnly, OperationId operation)
    {
        string folder = TestMediaFixture.NewFolder();
        string oldStem = casingOnly ? "Abc20-02 - Artist - Title" : Before;
        string newStem = casingOnly ? "ABC20-02 - Artist - Title" : After;
        string audio = Write(folder, oldStem + ".mp3", "audio");
        string graphics = Write(folder, oldStem + ".cdg", "graphics");
        string newAudio = Path.Combine(folder, newStem + ".mp3");
        string newGraphics = Path.Combine(folder, newStem + ".cdg");
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        string journal;
        using (var session = new WorkflowSession(store, new WorkflowData
        {
            Roots = [folder],
            Kind = RecoveryKind.FileMoves,
            OperationId = operation,
            Moves = [new() { Items = [WorkflowMoves.Move(audio, newAudio), WorkflowMoves.Move(graphics, newGraphics)] }]
        }))
        {
            journal = session.Journal;
            session.BeginMoveGroup(0);
            GroupingRename.Move(audio, newAudio);
        }

        Assert.Equal(operation.ToString(), Assert.Single(store.Find()).Action);
        var result = await new OperationExecutionService(store).ResumeAsync(journal);
        Assert.False(result.HasIssues);
        Assert.Equal("audio", File.ReadAllText(newAudio));
        Assert.Equal("graphics", File.ReadAllText(newGraphics));
        Assert.DoesNotContain(graphics, Directory.GetFiles(folder), StringComparer.Ordinal);
        Assert.Empty(store.Find());
    }

    private static string Write(string folder, string name, string value)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, value);
        return path;
    }
}
